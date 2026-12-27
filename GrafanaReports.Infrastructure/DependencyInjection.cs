using GrafanaReports.Domain.Grafana;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Infrastructure.Data;
using GrafanaReports.Infrastructure.Grafana;
using GrafanaReports.Infrastructure.Data.Repository;
using GrafanaReports.Infrastructure.Health;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GrafanaReports.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? "Host=localhost;Port=5432;Database=grafana_reports;Username=postgres;Password=postgres";

        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString));

        // Наложение миграций при старте приложения (схема БД создаётся миграциями).
        services.AddScoped<DatabaseMigrator>();

        services.AddScoped<IJobRepository, JobRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IIdempotencyRepository, IdempotencyRepository>();
        services.AddScoped<IJobSuggestionRepository, JobSuggestionRepository>();

        // Проверка БД для readiness: регистрируется здесь, но маркируется тегом "ready" —
        // её выполняет только /health/ready, liveness от БД не зависит.
        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

        AddGrafanaClient(services, configuration);

        return services;
    }

    /// <summary>
    /// Адаптер Grafana HTTP API. Адрес, токен и лимиты ожидания берутся из секции "Grafana";
    /// в тестах адрес подменяется на fake-сервис, учётные данные поставщика не нужны.
    /// </summary>
    private static void AddGrafanaClient(IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("Grafana");
        var options = new GrafanaClientOptions
        {
            BaseUrl = section[nameof(GrafanaClientOptions.BaseUrl)] ?? "http://localhost:3000",
            ApiKey = section[nameof(GrafanaClientOptions.ApiKey)],
            RequestTimeout = TimeSpan.FromSeconds(
                double.Parse(section[nameof(GrafanaClientOptions.RequestTimeout) + "Seconds"] ?? "30")),
            OperationTimeout = TimeSpan.FromSeconds(
                double.Parse(section[nameof(GrafanaClientOptions.OperationTimeout) + "Seconds"] ?? "90")),
            MaxAttempts = int.Parse(section[nameof(GrafanaClientOptions.MaxAttempts)] ?? "3")
        };

        services.AddSingleton(options);
        services.AddSingleton<IGrafanaClient>(sp =>
        {
            var http = new HttpClient { BaseAddress = new Uri(options.BaseUrl) };
            // Таймаут одной попытки; общий предел ожидания операции соблюдает сам адаптер.
            http.Timeout = options.RequestTimeout;
            return new GrafanaClient(http, options);
        });
    }
}
