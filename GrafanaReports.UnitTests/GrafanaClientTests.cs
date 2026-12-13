using System.Diagnostics;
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
/// Покрывает:
///   6.1 успешный вызов через адаптер и результат операции в проекте;
///   6.2 контракт ответа: HTTP-статус и обязательные заголовки, нарушенный контракт — предсказуемая ошибка;
///   6.3 валидный статус и заголовки, но ошибочное содержимое (пустые frames);
///   6.4 таймаут попытки и общий предел ожидания операции;
///   6.5 ограниченные повторы: причины (Transient/Permanent), лимит попыток и общий бюджет времени.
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

    #region 6.2 Контракт ответа: статус и заголовки

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "upstream_rejected")]   // 401 — сервисный аккаунт потерял доступ
    [InlineData(HttpStatusCode.Forbidden, "upstream_rejected")]      // 403
    [InlineData(HttpStatusCode.NotFound, "dashboard_not_found")]     // 404 — дашборда нет
    [InlineData(HttpStatusCode.BadGateway, "upstream_unavailable")]  // 5xx — временный сбой
    public async Task UnexpectedStatus_ThrowsContractError(HttpStatusCode status, string expectedCode)
    {
        // Arrange: статус вне контракта успеха; повторяем, чтобы Transient-случай не упёрся в пустой скрипт.
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.StatusResponse(status)));
        _grafana.RepeatLastResponse();
        var client = CreateClient();

        // Act
        var ex = await Assert.ThrowsAsync<GrafanaApiException>(() => client.QueryPanelDataAsync(Query));

        // Assert: предусмотренная ошибка с кодом по контракту; повтор при Permanent не делается.
        Assert.Equal(expectedCode, ex.Code);
        Assert.Equal((int)status, ex.StatusCode);
        Assert.Equal(status == HttpStatusCode.BadGateway
            ? GrafanaApiErrorKind.Transient : GrafanaApiErrorKind.Permanent, ex.Kind);

        // Permanent — один запрос без повторов; Transient — ровно лимит попыток.
        Assert.Equal(status == HttpStatusCode.BadGateway ? 3 : 1, _grafana.RequestCount);
    }

    [Fact]
    public async Task ContractViolation_BodyReadableButContentTypeWrong_ThrowsBadResponse()
    {
        // Arrange: тело полностью валидное и читаемое, но заголовок Content-Type нарушает контракт.
        var body = System.Text.Json.JsonSerializer.Serialize(new { results = new { } });
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.WrongContentTypeResponse(body)));
        var client = CreateClient();

        // Act
        var ex = await Assert.ThrowsAsync<GrafanaApiException>(() => client.QueryPanelDataAsync(Query));

        // Assert: ошибка контракта, повтор бессмысленен — ровно один запрос.
        Assert.Equal("upstream_bad_response", ex.Code);
        Assert.Equal(GrafanaApiErrorKind.Permanent, ex.Kind);
        Assert.Contains("Content-Type", ex.Message);
        Assert.Single(_grafana.Requests);
    }

    #endregion

    #region 6.3 Содержимое при валидном контракте

    [Fact]
    public async Task ValidContractButEmptyFrames_ThrowsBadResponse()
    {
        // Arrange: 200 OK, application/json, но 'frames' пустой — данных нет.
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.EmptyFramesResponse(2, 4)));
        var client = CreateClient();

        // Act
        var ex = await Assert.ThrowsAsync<GrafanaApiException>(() => client.QueryPanelDataAsync(Query));

        // Assert: содержимое проверено, повтор не делается.
        Assert.Equal("upstream_bad_response", ex.Code);
        Assert.Equal(GrafanaApiErrorKind.Permanent, ex.Kind);
        Assert.Contains("пустые данные", ex.Message);
        Assert.Single(_grafana.Requests);
    }

    [Fact]
    public async Task Tool_EmptyFrames_FailsWithContractError_NotSuccess()
    {
        // Регрессия 6.3: без проверки содержимого Tool считал бы такой ответ успехом
        // и выдавал бы пустой отчёт как корректный. С проверкой — предсказуемая ошибка.
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.EmptyFramesResponse(2, 4)));
        var tool = new GrafanaDataCollectingTool(CreateClient());

        // Act
        var result = await tool.ExecuteAsync(ValidParameters());

        // Assert
        Assert.False(result.Success);
        Assert.Contains("upstream_bad_response", result.Error);
    }

    #endregion

    #region 6.4 Ограничение ожидания

    [Fact]
    public async Task SlowResponse_RequestTimeoutFailsAttemptAndStopsAtOperationTimeout()
    {
        // Arrange: fake отвечает через 2 с; таймаут попытки 300 мс, общий бюджет 1.5 с, попыток можно 10.
        _grafana.Enqueue(async _ =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            return FakeGrafanaServer.SuccessResponse((2, 1, 1));
        });
        _grafana.RepeatLastResponse();
        var client = CreateClient(requestTimeout: TimeSpan.FromMilliseconds(300),
            operationTimeout: TimeSpan.FromMilliseconds(1500), maxAttempts: 10);

        // Act
        var sw = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<GrafanaApiException>(() => client.QueryPanelDataAsync(Query));
        sw.Stop();

        // Assert: операция завершилась ошибкой таймаута, не дожидаясь ответа fake,
        // и общий бюджет остановил повторы раньше лимита попыток.
        Assert.Equal("timeout", ex.Code);
        Assert.True(ex.IsTransient);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1.9),
            $"Операция должна завершиться по общему бюджету, а не ждать ответ: {sw.Elapsed}");
        Assert.True(_grafana.RequestCount < 10,
            $"Общий бюджет должен ограничить повторы: запросов {_grafana.RequestCount} при лимите 10 попыток.");
    }

    #endregion

    #region 6.5 Ограниченные повторы

    [Fact]
    public async Task TransientFailures_ThenSuccess_RetriesWithinLimit()
    {
        // Arrange: два временных сбоя подряд, затем успешный ответ — повтор разрешён и успешен.
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.StatusResponse(HttpStatusCode.ServiceUnavailable)));
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.StatusResponse(HttpStatusCode.TooManyRequests)));
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.SuccessResponse((2, 1, 3), (4, 1, 3))));
        var client = CreateClient(maxAttempts: 3);

        // Act
        var result = await client.QueryPanelDataAsync(Query);

        // Assert
        Assert.Equal(2, result.Panels.Count);
        Assert.Equal(3, _grafana.RequestCount); // исчерпаны не все попытки: успех на третьей
    }

    [Fact]
    public async Task PermanentFailure_NoRetry_SingleRequest()
    {
        // Arrange: 401 — отказ поставщика, повторять нельзя.
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.StatusResponse(HttpStatusCode.Unauthorized)));
        var client = CreateClient(maxAttempts: 3);

        // Act
        var ex = await Assert.ThrowsAsync<GrafanaApiException>(() => client.QueryPanelDataAsync(Query));

        // Assert
        Assert.Equal("upstream_rejected", ex.Code);
        Assert.Equal(GrafanaApiErrorKind.Permanent, ex.Kind);
        Assert.Single(_grafana.Requests); // ни одного повтора
    }

    [Fact]
    public async Task TransientFailures_Always_FailsAfterMaxAttempts()
    {
        // Arrange: Grafana недоступна постоянно — лимит попыток останавливает операцию.
        _grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.StatusResponse(HttpStatusCode.ServiceUnavailable)));
        _grafana.RepeatLastResponse();
        var client = CreateClient(maxAttempts: 3);

        // Act
        var ex = await Assert.ThrowsAsync<GrafanaApiException>(() => client.QueryPanelDataAsync(Query));

        // Assert
        Assert.Equal("upstream_unavailable", ex.Code);
        Assert.Equal(3, _grafana.RequestCount); // ровно лимит, не больше
    }

    #endregion

    private static GrafanaCollectParameters ValidParameters() => new(
        "team-sla", new[] { 2, 4 },
        new DateTimeOffset(new DateTime(2026, 12, 1), TimeSpan.Zero),
        new DateTimeOffset(new DateTime(2026, 12, 8), TimeSpan.Zero));
}
