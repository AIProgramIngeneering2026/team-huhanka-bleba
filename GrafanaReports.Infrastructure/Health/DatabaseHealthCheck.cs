using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GrafanaReports.Infrastructure.Health;

using GrafanaReports.Infrastructure.Data;

/// <summary>
/// Проверка доступности БД для readiness-проверки.
/// Readiness показывает неготовность принимать работу, если БД недоступна;
/// liveness-проверка эту зависимость не использует и от недоступности БД не зависит.
/// Ошибка соединения трактуется как Unhealthy, а не как исключение:
/// приложение продолжает работать и восстанавливает готовность само,
/// как только БД снова доступна.
/// </summary>
public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly AppDbContext _dbContext;

    public DatabaseHealthCheck(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var canConnect = await _dbContext.Database.CanConnectAsync(cancellationToken);
            return canConnect
                ? HealthCheckResult.Healthy("База данных доступна.")
                : HealthCheckResult.Unhealthy("База данных недоступна: соединение не установлено.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("База данных недоступна.", ex);
        }
    }
}