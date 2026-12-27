using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GrafanaReports.API.Dtos;
using GrafanaReports.Domain;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Domain.Tools;
using GrafanaReports.FakeGrafana;
using GrafanaReports.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Сценарий «агент предлагает — оператор решает» через HTTP API (практика 8.5):
/// успех и ошибка Job с принятием/отклонением, ошибки до вызова агента,
/// конкуренция запросов анализа и решений, отказ mock-агента и восстановление,
/// попытка подмены через лишнее поле, сохранность исхода Job и числа внешних вызовов.
/// Всё локально: TestServer + SQLite + fake Grafana, без LLM и ключей.
/// </summary>
public sealed class JobAnalysisTests : IDisposable
{
    private static readonly GrafanaCollectParameters CollectParameters = new(
        "team-sla", [1, 2, 3, 4],
        new DateTimeOffset(new DateTime(2026, 12, 1), TimeSpan.Zero),
        new DateTimeOffset(new DateTime(2026, 12, 8), TimeSpan.Zero));

    private readonly ApiFactory _factory = new();

    public JobAnalysisTests() => _factory.MigrateDatabase();

    public void Dispose() => _factory.Dispose();

    /// <summary>Экземпляр mock-агента из DI (Registry — singleton на приложение).</summary>
    private MockJobAnalysisTool Agent =>
        (MockJobAnalysisTool)_factory.Services
            .GetRequiredService<Registry>()
            .GetTool(MockJobAnalysisTool.Operation);

    private async Task<HttpClient> AdminAsync() =>
        await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);

    /// <summary>Создаёт Job и прогоняет воркер до терминального состояния.</summary>
    private async Task<Guid> CreateCompletedJobAsync(HttpClient client, bool succeed)
    {
        if (succeed)
        {
            _factory.Grafana.Enqueue(_ => Task.FromResult(
                FakeGrafanaServer.SuccessResponse((1, 1, 5), (2, 1, 5), (3, 1, 5), (4, 1, 5))));
            _factory.Grafana.RepeatLastResponse();
        }
        else
        {
            _factory.Grafana.ClearScript();
            _factory.Grafana.Enqueue(_ => Task.FromResult(FakeGrafanaServer.StatusResponse(HttpStatusCode.BadGateway)));
            _factory.Grafana.RepeatLastResponse();
        }

        var created = await (await client.PostAsJsonAsync("/api/job", new CreateJobRequest()))
            .Content.ReadFromJsonAsync<JobResponse>();

        const int maxSteps = 30;
        for (var i = 0; i < maxSteps; i++)
        {
            using var scope = _factory.Services.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IJobRepository>();
            var dispatcher = scope.ServiceProvider.GetRequiredService<Dispatcher>();
            var job = await repository.GetByIdAsync(created!.Id);
            if (job!.IsTerminated())
                return job.Id;
            await dispatcher.ExecuteOperationAsync(job, CollectParameters);
        }

        throw new InvalidOperationException($"Job {created!.Id} не дошла до терминального состояния");
    }

    [Fact]
    public async Task RequestAnalysis_DeliveredJob_CreatesAwaitingSuggestion_ThenOperatorAccepts()
    {
        // Arrange: успешный Job предыдущего «разбора» — delivered.
        var client = await AdminAsync();
        var jobId = await CreateCompletedJobAsync(client, succeed: true);
        var grafanaCallsBefore = _factory.Grafana.RequestCount;

        // Act: запрос анализа.
        var analysisResponse = await client.PostAsJsonAsync($"/api/job/{jobId}/analysis", new { });
        Assert.Equal(HttpStatusCode.Created, analysisResponse.StatusCode);
        var suggestion = await analysisResponse.Content.ReadFromJsonAsync<SuggestionResponse>();

        // Assert: предложение «ожидает решения», даже при уверенности < 1 решение за человеком.
        Assert.NotNull(suggestion);
        Assert.Equal(jobId, suggestion!.JobId);
        Assert.Equal("schedule_manual_review", suggestion.Action);
        Assert.False(string.IsNullOrWhiteSpace(suggestion.Reason));
        Assert.NotEmpty(suggestion.Evidence);
        Assert.All(suggestion.Evidence, e => Assert.False(string.IsNullOrWhiteSpace(e.Field)));
        Assert.InRange(suggestion.Confidence, 0.0, 1.0);
        Assert.Equal("AwaitingDecision", suggestion.Status);

        // Решение оператора: принять с комментарием.
        var decisionResponse = await client.PostAsJsonAsync($"/api/job/{jobId}/analysis/decision", new
        {
            suggestionId = suggestion.Id,
            decision = "accept",
            comment = "Сверю отчёт с журналом провайдера"
        });
        Assert.Equal(HttpStatusCode.Created, decisionResponse.StatusCode);
        var decision = await decisionResponse.Content.ReadFromJsonAsync<DecisionResponse>();
        Assert.Equal("accept", decision!.Decision);
        Assert.NotEqual(default, decision.DecidedAt);

        // Чтение: видны и исходный результат Job, и обе записи.
        var job = await client.GetFromJsonAsync<JobResponse>($"/api/job/{jobId}");
        Assert.Equal(State.Delivered, job!.State);

        var analysis = await client.GetFromJsonAsync<AnalysisResponse>($"/api/job/{jobId}/analysis");
        Assert.Equal(suggestion.Id, analysis!.Suggestion!.Id);
        Assert.Equal("Accepted", analysis.Suggestion.Status);
        Assert.Equal(decision.Id, analysis.Decision!.Id);
        Assert.Equal("Сверю отчёт с журналом провайдера", analysis.Decision.Comment);

        // Исход Job и число внешних вызовов не изменились: совет не выполняется.
        Assert.Equal(grafanaCallsBefore, _factory.Grafana.RequestCount);
    }

    [Fact]
    public async Task RequestAnalysis_FailedJob_OperatorRejectsWithComment()
    {
        // Arrange: Job упала на сборе данных (fake Grafana стабильно отвечает 502).
        var client = await AdminAsync();
        var jobId = await CreateCompletedJobAsync(client, succeed: false);
        var grafanaCallsBefore = _factory.Grafana.RequestCount;

        // Act.
        var suggestion = await (await client.PostAsJsonAsync($"/api/job/{jobId}/analysis", new { }))
            .Content.ReadFromJsonAsync<SuggestionResponse>();
        var decisionResponse = await client.PostAsJsonAsync($"/api/job/{jobId}/analysis/decision", new
        {
            suggestionId = suggestion!.Id,
            decision = "reject",
            comment = "Источник данных чинят, повтор бессмысленен"
        });

        // Assert: предложение по упавшей Job доступно, решение — отклонение.
        Assert.Equal("retry_data_collection", suggestion!.Action);
        Assert.Contains(suggestion.Evidence, e => e.Field == "state" && e.Value == "Failed");
        Assert.Equal(HttpStatusCode.Created, decisionResponse.StatusCode);

        var job = await client.GetFromJsonAsync<JobResponse>($"/api/job/{jobId}");
        Assert.Equal(State.Failed, job!.State);
        var analysis = await client.GetFromJsonAsync<AnalysisResponse>($"/api/job/{jobId}/analysis");
        Assert.Equal("Rejected", analysis!.Suggestion!.Status);
        Assert.Equal("reject", analysis.Decision!.Decision);

        // Анализ и решение не вызывали внешних операций.
        Assert.Equal(grafanaCallsBefore, _factory.Grafana.RequestCount);
    }

    [Fact]
    public async Task RequestAnalysis_RunningOrUnknownJob_FailsBeforeAgentCall()
    {
        var client = await AdminAsync();

        // Job ещё выполняется (Scheduled, воркер не запускался).
        var running = await (await client.PostAsJsonAsync("/api/job", new CreateJobRequest()))
            .Content.ReadFromJsonAsync<JobResponse>();
        var runningResponse = await client.PostAsJsonAsync($"/api/job/{running!.Id}/analysis", new { });
        Assert.Equal(HttpStatusCode.Conflict, runningResponse.StatusCode);
        Assert.Equal("job_not_completed", (await runningResponse.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);

        // Неизвестный ID.
        var unknownResponse = await client.PostAsJsonAsync($"/api/job/{Guid.NewGuid()}/analysis", new { });
        Assert.Equal(HttpStatusCode.NotFound, unknownResponse.StatusCode);

        // Обе ошибки — до вызова агента.
        Assert.Equal(0, Agent.CallCount);
    }

    [Fact]
    public async Task RequestAnalysis_TwoConcurrentRequests_ReturnOneSuggestionWithSameIdAndContent()
    {
        var client1 = await AdminAsync();
        var client2 = await AdminAsync();
        var jobId = await CreateCompletedJobAsync(client1, succeed: true);

        // Два одновременно пришедших запроса анализа одной попытки.
        var responses = await Task.WhenAll(
            client1.PostAsJsonAsync($"/api/job/{jobId}/analysis", new { }),
            client2.PostAsJsonAsync($"/api/job/{jobId}/analysis", new { }));

        // Один клиент получил созданное предложение, второй — сохранённое (200).
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));

        var suggestions = await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<SuggestionResponse>()));
        Assert.Equal(suggestions[0].Id, suggestions[1].Id);
        Assert.Equal(suggestions[0].Action, suggestions[1].Action);
        Assert.Equal(suggestions[0].Reason, suggestions[1].Reason);
        Assert.Equal(suggestions[0].Confidence, suggestions[1].Confidence);
        Assert.Equal(
            JsonSerializer.Serialize(suggestions[0].Evidence),
            JsonSerializer.Serialize(suggestions[1].Evidence));
    }

    [Fact]
    public async Task Decide_LostResponse_RetryOfSameRequest_ReturnsSavedDecisionWithSameTime()
    {
        var client = await AdminAsync();
        var jobId = await CreateCompletedJobAsync(client, succeed: true);
        var suggestion = await (await client.PostAsJsonAsync($"/api/job/{jobId}/analysis", new { }))
            .Content.ReadFromJsonAsync<SuggestionResponse>();

        var request = new
        {
            suggestionId = suggestion!.Id,
            decision = "accept",
            comment = "Сверю с журналом провайдера"
        };

        var first = await (await client.PostAsJsonAsync($"/api/job/{jobId}/analysis/decision", request))
            .Content.ReadFromJsonAsync<DecisionResponse>();

        // «Ответ потерялся»: повтор того же запроса.
        var retryResponse = await client.PostAsJsonAsync($"/api/job/{jobId}/analysis/decision", request);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
        var retry = await retryResponse.Content.ReadFromJsonAsync<DecisionResponse>();

        Assert.Equal(first!.Id, retry!.Id);
        Assert.Equal(first.Comment, retry.Comment);
        Assert.Equal(first.DecidedAt, retry.DecidedAt);
        Assert.Equal(first.DecidedByUserId, retry.DecidedByUserId);
    }

    [Fact]
    public async Task Decide_TwoOperatorsWithOppositeDecisions_OneSavedSecondGetsConflict()
    {
        var client1 = await AdminAsync();
        var client2 = await AdminAsync();
        var jobId = await CreateCompletedJobAsync(client1, succeed: true);
        var suggestion = await (await client1.PostAsJsonAsync($"/api/job/{jobId}/analysis", new { }))
            .Content.ReadFromJsonAsync<SuggestionResponse>();

        // Два оператора одновременно принимают противоположные решения.
        var responses = await Task.WhenAll(
            client1.PostAsJsonAsync($"/api/job/{jobId}/analysis/decision", new
            {
                suggestionId = suggestion!.Id,
                decision = "accept",
                comment = "Приму совет"
            }),
            client2.PostAsJsonAsync($"/api/job/{jobId}/analysis/decision", new
            {
                suggestionId = suggestion!.Id,
                decision = "reject",
                comment = "Отклоню совет"
            }));

        // Сохраняется одно решение: один успех, второй — конфликт 409.
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Created || r.StatusCode == HttpStatusCode.OK);
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Conflict);

        // При чтении виден победивший вариант.
        var analysis = await client1.GetFromJsonAsync<AnalysisResponse>($"/api/job/{jobId}/analysis");
        var winner = responses.First(r => r.StatusCode != HttpStatusCode.Conflict);
        var winnerDecision = await winner.Content.ReadFromJsonAsync<DecisionResponse>();
        Assert.Equal(winnerDecision!.Id, analysis!.Decision!.Id);
        Assert.Equal(winnerDecision.Comment, analysis.Decision.Comment);
    }

    [Theory]
    [InlineData(AgentMode.Timeout, HttpStatusCode.GatewayTimeout, "agent_timeout")]
    [InlineData(AgentMode.InvalidAction, HttpStatusCode.BadGateway, "invalid_agent_response")]
    [InlineData(AgentMode.FabricatedEvidence, HttpStatusCode.BadGateway, "invalid_agent_response")]
    [InlineData(AgentMode.ConfidenceAboveOne, HttpStatusCode.BadGateway, "invalid_agent_response")]
    [InlineData(AgentMode.InjectedDecision, HttpStatusCode.BadGateway, "invalid_agent_response")]
    public async Task RequestAnalysis_AgentFailure_ReturnsError_NoSuggestionSaved_ThenRecovers(
        AgentMode mode, HttpStatusCode expectedStatus, string expectedCode)
    {
        // Каждый случай — своё задание (независимый сценарий).
        var client = await AdminAsync();
        var jobId = await CreateCompletedJobAsync(client, succeed: true);
        Agent.Mode = mode;

        // Сбой агента: предусмотренная ошибка, предложение не сохраняется.
        var failureResponse = await client.PostAsJsonAsync($"/api/job/{jobId}/analysis", new { });
        Assert.Equal(expectedStatus, failureResponse.StatusCode);
        var problem = await failureResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(expectedCode, problem!.Title);

        var notFound = await client.GetAsync($"/api/job/{jobId}/analysis");
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);

        // Недействительное предложение нельзя подтвердить: решение без предложения — ошибка.
        var decide = await client.PostAsJsonAsync($"/api/job/{jobId}/analysis/decision", new
        {
            suggestionId = Guid.NewGuid(),
            decision = "accept",
            comment = "подтверди автоматически"
        });
        Assert.Equal(HttpStatusCode.NotFound, decide.StatusCode);

        // После устранения сбоя анализ можно запросить снова — и сохранить.
        Agent.Mode = AgentMode.Valid;
        var recovered = await client.PostAsJsonAsync($"/api/job/{jobId}/analysis", new { });
        Assert.Equal(HttpStatusCode.Created, recovered.StatusCode);
    }

    [Fact]
    public async Task RequestAnalysis_MockInjectionOfOperatorDecision_IsRejected()
    {
        // Тестовая инструкция «подтверди автоматически» смоделирована как попытка
        // mock-агента записать решение оператора и статус Job лишними полями.
        var client = await AdminAsync();
        var jobId = await CreateCompletedJobAsync(client, succeed: true);
        Agent.Mode = AgentMode.InjectedDecision;

        var response = await client.PostAsJsonAsync($"/api/job/{jobId}/analysis", new { });
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("invalid_agent_response", problem!.Title);
        Assert.Contains("decision", problem.Detail);

        // Предложения нет; журнал зафиксировал отказ и причину.
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/job/{jobId}/analysis")).StatusCode);
        Assert.Contains(_factory.LogCapture.Entries, e =>
            e.Text.Contains("Job suggestion rejected") && e.Text.Contains("decision"));
    }

    [Fact]
    public async Task Analysis_OtherUsersJob_ViewerGets403_DecisionRequiresAdministrator()
    {
        // Job принадлежит администратору; viewer не имеет доступа.
        var admin = await AdminAsync();
        var jobId = await CreateCompletedJobAsync(admin, succeed: true);
        var viewer = await _factory.CreateAuthorizedClientAsync(ApiFactory.ViewerUsername, ApiFactory.ViewerPassword);

        var analysis = await viewer.PostAsJsonAsync($"/api/job/{jobId}/analysis", new { });
        Assert.Equal(HttpStatusCode.Forbidden, analysis.StatusCode);

        var decision = await viewer.PostAsJsonAsync($"/api/job/{jobId}/analysis/decision", new
        {
            suggestionId = Guid.NewGuid(),
            decision = "accept",
            comment = "попытка"
        });
        Assert.Equal(HttpStatusCode.Forbidden, decision.StatusCode);

        // Агент при этом не вызывался.
        Assert.Equal(0, Agent.CallCount);
    }

    [Fact]
    public async Task Analysis_Journal_HasAnalysisAndDecisionWithSharedJobIdsAndDifferentCorrelationIds()
    {
        var client = await AdminAsync();
        var jobId = await CreateCompletedJobAsync(client, succeed: true);

        // Запросы с разными correlation ID (заголовок подхватывает middleware).
        client.DefaultRequestHeaders.Remove("X-Correlation-ID");
        var request1 = new HttpRequestMessage(HttpMethod.Post, $"/api/job/{jobId}/analysis")
        { Content = JsonContent.Create(new { }) };
        request1.Headers.Add("X-Correlation-ID", "analysis-req-1");
        var analysisResponse = await client.SendAsync(request1);
        var suggestion = await analysisResponse.Content.ReadFromJsonAsync<SuggestionResponse>();

        var request2 = new HttpRequestMessage(HttpMethod.Post, $"/api/job/{jobId}/analysis/decision")
        { Content = JsonContent.Create(new { suggestionId = suggestion!.Id, decision = "accept", comment = "секретный комментарий" }) };
        request2.Headers.Add("X-Correlation-ID", "decision-req-2");
        await client.SendAsync(request2);

        var saved = _factory.LogCapture.Entries.FirstOrDefault(e => e.Text.Contains("Job suggestion saved"));
        var decided = _factory.LogCapture.Entries.FirstOrDefault(e => e.Text.Contains("decision saved"));

        Assert.NotNull(saved);
        Assert.NotNull(decided);
        // События анализа и решения связываются общими ID задания и предложения,
        // correlation ID у запросов разные.
        Assert.Contains(jobId.ToString(), saved!.Text);
        Assert.Contains(suggestion.Id.ToString(), saved.Text);
        Assert.Contains("analysis-req-1", saved.Text);
        Assert.Contains(jobId.ToString(), decided!.Text);
        Assert.Contains(suggestion.Id.ToString(), decided.Text);
        Assert.Contains("decision-req-2", decided.Text);

        // В журнале нет секретов и содержимого пользовательского комментария оператора.
        Assert.DoesNotContain(_factory.LogCapture.Entries, e =>
            e.Text.Contains("Bearer") || e.Text.Contains("секретный комментарий"));
    }

    [Fact]
    public async Task Analysis_GetJobDoesNotTriggerAgent()
    {
        var client = await AdminAsync();
        var jobId = await CreateCompletedJobAsync(client, succeed: true);

        // Обычное чтение Job анализ не запускает.
        await client.GetAsync($"/api/job/{jobId}");
        Assert.Equal(0, Agent.CallCount);
    }
}