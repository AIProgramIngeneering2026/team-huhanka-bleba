using System.Net.Http.Headers;
using System.Net.Http.Json;
using GrafanaReports.API.Dtos;
using GrafanaReports.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public ApiFactory()
    {
        // Соединение держим открытым всё время жизни фабрики: база SQLite в памяти живёт, пока открыто соединение.
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            // Заменяем PostgreSQL на тестовую SQLite, остальная регистрация — как в проде.
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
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
        if (disposing)
            _connection.Dispose();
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
