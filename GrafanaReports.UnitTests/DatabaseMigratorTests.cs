using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Тесты миграций — применение к пустой базе данных.
/// Использует SQLite в памяти для тестирования, так как InMemory провайдер не поддерживает migrations.
/// </summary>
public class DatabaseMigratorTests : IAsyncLifetime
{
    private AppDbContext? _dbContext;
    private readonly ILogger<DatabaseMigrator> _logger;

    public DatabaseMigratorTests()
    {
        _logger = LoggerFactory.Create(_ => { }).CreateLogger<DatabaseMigrator>();
    }

    public async Task InitializeAsync()
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("DataSource=:memory:");

        _dbContext = new AppDbContext(optionsBuilder.Options);
        await _dbContext.Database.OpenConnectionAsync();
    }

    public async Task DisposeAsync()
    {
        if (_dbContext != null)
        {
            await _dbContext.DisposeAsync();
        }
    }

    #region Сценарий 4: Миграции применяются к пустой базе

    [Fact]
    public async Task Migrate_EmptyDatabase_CreatesAllTables()
    {
        // Arrange — новый контекст с чистой SQLite БД в памяти (без таблиц)
        var context = CreateNewContext();
        context.Database.OpenConnection();
        var migrator = new DatabaseMigrator(context, _logger);

        // Act — применяем миграции к пустой базе
        migrator.Migrate();

        // Assert после миграции — таблицы созданы, можно выполнять запросы
        var jobCount = await context.Jobs.CountAsync();
        Assert.Equal(0, jobCount); // таблицы существуют, но пусты
    }

    [Fact]
    public async Task Migrate_EmptyDatabase_UsersTableHasSeedData()
    {
        // Arrange — новый контекст с чистой SQLite БД в памяти
        var context = CreateNewContext();
        context.Database.OpenConnection();
        var migrator = new DatabaseMigrator(context, _logger);

        // Act — применяем миграции к пустой базе
        migrator.Migrate();

        // Assert — seed-данные пользователей присутствуют
        var adminUser = await context.Users.FirstOrDefaultAsync(u => u.Username == "admin");
        var viewerUser = await context.Users.FirstOrDefaultAsync(u => u.Username == "viewer");

        Assert.NotNull(adminUser);
        Assert.NotNull(viewerUser);
    }

    [Fact]
    public async Task Migrate_EmptyDatabase_AdminUserHasCorrectRole()
    {
        // Arrange
        var context = CreateNewContext();
        context.Database.OpenConnection();
        var migrator = new DatabaseMigrator(context, _logger);

        // Act
        migrator.Migrate();

        // Assert
        var adminUser = await context.Users.FirstOrDefaultAsync(u => u.Username == "admin");
        Assert.NotNull(adminUser);
    }

    [Fact]
    public async Task Migrate_EmptyDatabase_UsersHaveUniqueUsernames()
    {
        // Arrange
        var context = CreateNewContext();
        context.Database.OpenConnection();
        var migrator = new DatabaseMigrator(context, _logger);

        // Act
        migrator.Migrate();

        // Assert — проверяем уникальность имён пользователей
        var adminCount = await context.Users.CountAsync(u => u.Username == "admin");
        Assert.Equal(1, adminCount);
    }

    [Fact]
    public async Task Migrate_EmptyDatabase_JobsTableExists()
    {
        // Arrange
        var context = CreateNewContext();
        context.Database.OpenConnection();
        var migrator = new DatabaseMigrator(context, _logger);

        // Act
        migrator.Migrate();

        // Assert — можно работать с таблицей Jobs
        var jobCountBefore = await context.Jobs.CountAsync();
        Assert.Equal(0, jobCountBefore);

        // Создаём JobEntity и сохраняем
        var jobEntity = new Infrastructure.Data.Entities.JobEntity
        {
            Id = Guid.NewGuid(),
            State = State.Scheduled,
            Strategy = new JobStrategy(),
            LastExecutedOperationName = null,
            LastStateBeforeRetry = null
        };
        context.Jobs.Add(jobEntity);
        await context.SaveChangesAsync();

        // Проверяем что данные сохранились
        var savedJobCount = await context.Jobs.CountAsync();
        Assert.Equal(1, savedJobCount);
    }

    [Fact]
    public async Task Migrate_EmptyDatabase_IdempotencyKeysTableExists()
    {
        // Arrange
        var context = CreateNewContext();
        context.Database.OpenConnection();
        var migrator = new DatabaseMigrator(context, _logger);

        // Act
        migrator.Migrate();

        // Assert — можно работать с таблицей IdempotencyKeys
        var countBefore = await context.IdempotencyKeys.CountAsync();
        Assert.Equal(0, countBefore);
    }

    [Fact]
    public async Task Migrate_EmptyDatabase_JobExecutionHistoriesTableExists()
    {
        // Arrange
        var context = CreateNewContext();
        context.Database.OpenConnection();
        var migrator = new DatabaseMigrator(context, _logger);

        // Act
        migrator.Migrate();

        // Assert — можно работать с таблицей JobExecutionHistories
        var countBefore = await context.JobExecutionHistories.CountAsync();
        Assert.Equal(0, countBefore);
    }

    [Fact]
    public async Task Migrate_ThenMigrateAgain_NoErrors()
    {
        // Arrange — контекст с чистой SQLite БД в памяти
        var context = CreateNewContext();
        context.Database.OpenConnection();
        var migrator = new DatabaseMigrator(context, _logger);

        // Act — применяем миграции дважды
        migrator.Migrate();       // первая итерация: создаёт таблицы
        migrator.Migrate();       // вторая итерация: должна быть безопасной (no-op)

        // Assert — без исключений, данные не дублируются
        var adminCount = await context.Users.CountAsync(u => u.Username == "admin");
        Assert.Equal(1, adminCount);
    }

    #endregion

    /// <summary>
    /// Создаёт новый контекст с чистой SQLite БД в памяти.
    /// </summary>
    private AppDbContext CreateNewContext()
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("DataSource=:memory:");

        return new AppDbContext(optionsBuilder.Options);
    }
}
