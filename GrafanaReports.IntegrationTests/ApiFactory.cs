using System.Net.Http.Headers;
using System.Net.Http.Json;
using GrafanaReports.API.Dtos;
using GrafanaReports.Domain.Grafana;
using GrafanaReports.FakeGrafana;
using GrafanaReports.Infrastructure.Data;
using GrafanaReports.Infrastructure.Grafana;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Поднимает настоящий API в памяти процесса (TestServer) поверх настоящей БД.
/// БД — SQLite в памяти: каждая фабрика получает свою пустую базу, на которую
/// накатываются те же миграции EF, что и в проде. Ничего не мокается.
/// Одна фабрика — на один тест, поэтому тесты не зависят друг от друга и от порядка запуска.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string AdminUsername = "admin";
    public const string AdminPassword = "Admin@123";
    public const string ViewerUsername = "viewer";
    public const string ViewerPassword = "Viewer@123";

    private readonly string _connectionString;
    private readonly SqliteConnection? _connection;
    private readonly bool _unhealthyDatabase;
    private readonly SqliteConnection? _externalConnection;

    /// <summary>
    /// Fake Grafana HTTP API: адрес зависимости IGrafanaClient подменяется на него,
    /// поэтому тесты не требуют настоящего Grafana и учётных данных поставщика.
    /// </summary>
    public FakeGrafanaServer Grafana { get; } = new();

    /// <summary>
    /// Сборщик записей журнала: тесты проверяют события Job (идентификаторы,
    /// correlation ID, коды ошибок, отсутствие секретов) по нему.
    /// </summary>
    public CapturingLoggerProvider LogCapture { get; } = new();

    public ApiFactory()
    {
        // Именованная база в памяти с общим кэшем: каждый контекст открывает собственное
        // соединение (настоящая конкурентность запросов), а данные живут, пока открыт якорный
        // connection этой фабрики. Так конкурентные сценарии (два оператора, два запроса анализа)
        // выполняются по-настоящему, а не последовательно на одном соединении.
        _connectionString = $"Data Source=GrafanaReports-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _connection = new SqliteConnection(_connectionString);
        _connection.Open();
    }

    /// <summary>
    /// Фабрика с «лежачей» БД: вместо SQLite — PostgreSQL на заведомо свободном порту.
    /// Приложение стартует (миграции не накладываются), readiness отчитывает неготовность,
    /// liveness остаётся живым — так проверяется правило 7.3.
    /// </summary>
    public ApiFactory(bool unhealthyDatabase)
    {
        _unhealthyDatabase = unhealthyDatabase;
        if (!unhealthyDatabase)
            _connection.Open();
    }

    /// <summary>
    /// Фабрика поверх уже открытого соединения (внешней БД). Используется для сценария
    /// «перезапуск приложения»: вторая фабрика на том же соединении видит те же данные,
    /// что и первая (практика 8.4).
    /// </summary>
    public ApiFactory(SqliteConnection connection)
    {
        _externalConnection = connection;
        if (_externalConnection.State != System.Data.ConnectionState.Open)
            _externalConnection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        // Все записи журнала API и воркера попадают в LogCapture.
        builder.ConfigureLogging(logging => logging.AddProvider(LogCapture));

        builder.ConfigureServices(services =>
        {
            if (_unhealthyDatabase)
            {
                // БД «лежит»: адрес на свободный порт, соединение отказывает сразу.
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseNpgsql(
                    "Host=127.0.0.1;Port=1;Database=unavailable;Username=test;Password=test;Timeout=2"));
            }
            else if (_externalConnection is not null)
            {
                // Сценарий «перезапуск приложения»: та же база, открытая снаружи.
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(_externalConnection));
            }
            else
            {
                // Заменяем PostgreSQL на тестовую SQLite, остальная регистрация — как в проде.
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connectionString));
            }

            // Внешняя интеграция: настоящий адаптер GrafanaClient, но адрес — fake-сервис на localhost.
            services.RemoveAll<IGrafanaClient>();
            services.AddSingleton<IGrafanaClient>(_ => new GrafanaClient(
                new HttpClient { BaseAddress = new Uri(Grafana.BaseUrl) },
                new GrafanaClientOptions
                {
                    BaseUrl = Grafana.BaseUrl,
                    ApiKey = "test-service-account"
                }));
        });
    }

    /// <summary>
    /// Применяет миграции к пустой базе — так же, как это делается при развёртывании.
    /// </summary>
    public void MigrateDatabase()
    {
        using var scope = Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        new DatabaseMigrator(context, NullLogger<DatabaseMigrator>.Instance).Migrate();
    }

    /// <summary>
    /// Создаёт HTTP-клиент, залогиненный через настоящий POST /api/auth/login.
    /// </summary>
    public async Task<HttpClient> CreateAuthorizedClientAsync(string username, string password)
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Username = username,
            Password = password
        });
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && _externalConnection is null)
            _connection?.Dispose();
    }
}

internal static class ServiceCollectionExtensions
{
    public static void RemoveAll<T>(this IServiceCollection services)
    {
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(T)).ToList())
            services.Remove(descriptor);
    }
}
