using System.Net;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Практика 7.3 — состояние сервиса.
/// Правила:
///   - /health/live (liveness): процесс жив; от временной недоступности БД не зависит;
///   - /health/ready (readiness): готовность принимать работу; не готов,
///     если БД, обязательная для приёма Job, недоступна.
///
/// Сценарий «остановили БД → readiness не готова → запустили БД → восстановление
/// без перезапуска приложения» проверяется на настоящем приложении и настоящей СУБД
/// (docker compose) — команды и результаты приведены в отчёте практики 7.
/// Здесь проверяются обе ветки правила на поднятом в памяти приложении.
/// </summary>
public sealed class HealthChecksTests
{
    [Fact]
    public async Task WhenDatabaseAvailable_BothLivenessAndReadinessAreHealthy()
    {
        using var factory = new ApiFactory();
        factory.MigrateDatabase();
        var client = factory.CreateClient();

        var liveness = await client.GetAsync("/health/live");
        var readiness = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, readiness.StatusCode);
        Assert.Contains("Healthy", await readiness.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task WhenDatabaseUnavailable_ReadinessIsUnreadyWhileLivenessStaysAlive()
    {
        using var factory = new ApiFactory(unhealthyDatabase: true);
        var client = factory.CreateClient();

        var liveness = await client.GetAsync("/health/live");
        var readiness = await client.GetAsync("/health/ready");

        // Liveness не зависит от БД: процесс жив, даже когда БД недоступна
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);

        // Readiness показывает неготовность: БД, обязательная для приёма работы, недоступна
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readiness.StatusCode);
        var body = await readiness.Content.ReadAsStringAsync();
        Assert.Contains("Unhealthy", body);
    }
}