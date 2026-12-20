using GrafanaReports.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Миграции EF применяются к пустой базе и дают рабочую схему с сидами пользователей.
/// </summary>
public sealed class MigrationTests : IDisposable
{
    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public void Migrate_EmptyDatabase_AppliesAllMigrations()
    {
        // Приложение накладывает миграции при старте (Program.cs): к моменту, когда
        // фабрика подняла API в памяти, схема уже создана.
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(context.Database.GetMigrations(), context.Database.GetAppliedMigrations());
        Assert.Empty(context.Database.GetPendingMigrations());

        // Повторное применение ничего не меняет (идемпотентность).
        _factory.MigrateDatabase();

        Assert.Equal(context.Database.GetMigrations(), context.Database.GetAppliedMigrations());
        Assert.Empty(context.Database.GetPendingMigrations());
    }

    [Fact]
    public async Task Migrate_EmptyDatabase_CreatesEmptyTablesAndSeedsUsers()
    {
        // Arrange
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Act
        _factory.MigrateDatabase();

        // Assert
        Assert.Equal(0, await context.Jobs.CountAsync());
        Assert.Equal(0, await context.JobExecutionHistories.CountAsync());
        Assert.Equal(0, await context.IdempotencyKeys.CountAsync());
        Assert.Equal(
            new[] { ApiFactory.AdminUsername, ApiFactory.ViewerUsername },
            await context.Users.OrderBy(u => u.Username).Select(u => u.Username).ToArrayAsync());
    }

    [Fact]
    public async Task Migrate_AlreadyMigratedDatabase_DoesNothing()
    {
        // Arrange
        _factory.MigrateDatabase();

        // Act
        _factory.MigrateDatabase();

        // Assert
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await context.Users.CountAsync());
    }
}
