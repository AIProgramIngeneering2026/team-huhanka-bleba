using System.Net;
using GrafanaReports.Domain.Grafana;
using GrafanaReports.Domain.Tools;
using GrafanaReports.FakeGrafana;
using GrafanaReports.Infrastructure.Grafana;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Тесты внешней интеграции Grafana (практика 6): адаптер IGrafanaClient ходит в Grafana
/// HTTP API через адрес из конфигурации, поэтому здесь адрес подменяется на fake-сервис
/// (GrafanaReports.FakeGrafana) — тесты доступны из чистого клона без учётных данных поставщика.
///
/// Этот коммит — пункт 6.1: успешный вызов через адаптер подтверждает результат операции.
/// Контракт ответа, содержимое, таймауты и повторы добавляются следующими шагами.
/// </summary>
public class GrafanaClientTests : IAsyncLifetime
{
    private FakeGrafanaServer _grafana = null!;

    public async Task InitializeAsync() => _grafana = new FakeGrafanaServer();

    public async Task DisposeAsync() => await _grafana.DisposeAsync();

    private static readonly GrafanaPanelQuery Query = new(
        "team-sla", new[] { 2, 4 },
        new DateTimeOffset(new DateTime(2026, 12, 1), TimeSpan.Zero),
        new DateTimeOffset(new DateTime(2026, 12, 8), TimeSpan.Zero));

    private GrafanaClient CreateClient(
        TimeSpan? requestTimeout = null, TimeSpan? operationTimeout = null, int maxAttempts = 3) =>
        new(new HttpClient { BaseAddress = new Uri(_grafana.BaseUrl) },
            new GrafanaClientOptions
            {
                BaseUrl = _grafana.BaseUrl,
                ApiKey = "service-account-token",
                RequestTimeout = requestTimeout ?? TimeSpan.FromSeconds(30),
                OperationTimeout = operationTimeout ?? TimeSpan.FromSeconds(90),
                MaxAttempts = maxAttempts
            });

    #region 6.1 Адаптер и успешный вызов

    [Fact]
    public async Task SuccessResponse_ReturnsPanelData_AndSendsContractRequest()
    {
        // Arrange: fake отдаёт валидный ответ по контракту — по одному фрейму на панель.
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.SuccessResponse((2, 1, 10), (4, 1, 5))));
        var client = CreateClient();

        // Act
        var result = await client.QueryPanelDataAsync(Query);

        // Assert: результат операции — данные обеих панелей, точки посчитаны.
        Assert.Equal(2, result.Panels.Count);
        Assert.Equal(new[] { 2, 4 }, result.Panels.Select(p => p.PanelId));
        Assert.Equal(1, result.Panels[0].Frames);
        Assert.Equal(10, result.Panels[0].Points);
        Assert.Equal(1, result.Panels[1].Frames);
        Assert.Equal(5, result.Panels[1].Points);
        Assert.Equal(15, result.TotalPoints);

        // Запрос ушёл в Grafana по контракту: POST /api/ds/query, токен, тело с refId панелей.
        var request = Assert.Single(_grafana.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("/api/ds/query", request.Path);
        Assert.Equal("Bearer service-account-token", request.Header("Authorization"));
        Assert.Contains("\"refId\":\"p2\"", request.Body);
        Assert.Contains("\"refId\":\"p4\"", request.Body);
    }

    [Fact]
    public async Task Tool_SuccessfulCall_ReturnsCollectedDataAsOperationResult()
    {
        // Arrange: проверка уровня проекта — Tool получает результат операции из адаптера.
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.SuccessResponse((2, 1, 7), (4, 1, 3))));
        var tool = new GrafanaDataCollectingTool(CreateClient());

        // Act
        var result = await tool.ExecuteAsync(ValidParameters());

        // Assert
        Assert.True(result.Success, result.Error);
        var data = Assert.IsType<GrafanaQueryResult>(result.Data);
        Assert.Equal(2, data.Panels.Count);
        Assert.Equal(10, data.TotalPoints);
        Assert.Single(_grafana.Requests);
    }

    #endregion

    private static GrafanaCollectParameters ValidParameters() => new(
        "team-sla", new[] { 2, 4 },
        new DateTimeOffset(new DateTime(2026, 12, 1), TimeSpan.Zero),
        new DateTimeOffset(new DateTime(2026, 12, 8), TimeSpan.Zero));
}
