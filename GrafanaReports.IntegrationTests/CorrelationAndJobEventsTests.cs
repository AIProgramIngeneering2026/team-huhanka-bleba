using System.Net;
using System.Net.Http.Headers;
using Xunit.Abstractions;
using System.Net.Http.Json;
using System.Text.Json;
using GrafanaReports.API.Dtos;
using GrafanaReports.API.Middleware;
using GrafanaReports.Domain;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Observability;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Domain.Tools;
using GrafanaReports.FakeGrafana;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Практика 7.1–7.2: структурированные события Job и связь событий по correlation ID.
///
/// Проверяется полный путь: запрос создания Job → фоновое выполнение (Dispatcher с
/// журналом) → последующий запрос состояния. Каждому HTTP-запросу назначается свой
/// correlation ID (заголовок X-Correlation-ID), события фонового выполнения содержат
/// correlation ID запроса создания и job_id. Отдельный тест проверяет, что секреты и
/// содержимое пользовательских данных в журнал не попадают.
/// </summary>
public sealed class CorrelationAndJobEventsTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly ITestOutputHelper _output;

    private static readonly GrafanaCollectParameters CollectParameters = new(
        "team-sla", [1, 2, 3, 4],
        new DateTimeOffset(new DateTime(2026, 12, 1), TimeSpan.Zero),
        new DateTimeOffset(new DateTime(2026, 12, 8), TimeSpan.Zero));

    public CorrelationAndJobEventsTests(ITestOutputHelper output)
    {
        _output = output;
        _factory.MigrateDatabase();
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task CreateJob_WithProvidedCorrelationId_EchoesHeaderAndLogsJobCreated()
    {
        // Arrange
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        client.DefaultRequestHeaders.Add("X-Correlation-ID", "create-req-42");

        // Act
        var response = await client.PostAsJsonAsync("/api/job", new CreateJobRequest());
        var created = await response.Content.ReadFromJsonAsync<JobResponse>();

        // Assert — correlation ID клиента вернулся в ответе тем же заголовком
        Assert.Equal("create-req-42", response.Headers.GetValues("X-Correlation-ID").Single());

        // Событие создания содержит job_id и correlation ID запроса создания
        var jobCreated = Assert.Single(_factory.LogCapture.Entries,
            e => e.Text.Contains("Job created") && e.Text.Contains(created!.Id.ToString()));
        Assert.Contains("CorrelationId=create-req-42", jobCreated.Text);
    }

    [Fact]
    public async Task CreateJob_WithoutCorrelationIdHeader_ServerGeneratesOne()
    {
        // Arrange
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);

        // Act
        var response = await client.PostAsJsonAsync("/api/job", new CreateJobRequest());
        var correlationId = response.Headers.GetValues("X-Correlation-ID").Single();

        // Assert — сервер сгенерировал собственный идентификатор запроса
        Assert.False(string.IsNullOrWhiteSpace(correlationId));
        Assert.True(Guid.TryParse(correlationId, out _));
        var created = await response.Content.ReadFromJsonAsync<JobResponse>();
        Assert.Contains(_factory.LogCapture.Entries,
            e => e.Text.Contains("Job created") && e.Text.Contains(correlationId));
    }

    [Fact]
    public async Task FullJobFlow_CreationAndBackgroundAndStateRead_EventsAreLinkedByJobId()
    {
        // Arrange — запрос создания со своим correlation ID (заголовок кладём только в этот запрос,
        // чтобы последующий запрос состояния получил свой correlation ID)
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        using var createRequest = new HttpRequestMessage(HttpMethod.Post, "/api/job")
        {
            Content = JsonContent.Create(new CreateJobRequest())
        };
        createRequest.Headers.Add("X-Correlation-ID", "create-req-77");
        var createResponse = await client.SendAsync(createRequest);
        createResponse.EnsureSuccessStatusCode();
        var created = await createResponse.Content.ReadFromJsonAsync<JobResponse>();

        // Act — фоновое выполнение: тот же путь, что и у воркера (Dispatcher + БД),
        // адрес Grafana — fake-сервис с валидным ответом
        _factory.Grafana.Enqueue(_ => Task.FromResult(
            FakeGrafanaServer.SuccessResponse((1, 1, 5), (2, 1, 5), (3, 1, 5), (4, 1, 5))));
        _factory.Grafana.RepeatLastResponse();
        await RunWorkerStepAsync(created!.Id);

        // Последующий запрос состояния — БЕЗ заголовка: свой correlation ID, но тот же job_id
        var stateResponse = await client.GetAsync($"/api/job/{created.Id}");
        var stateCorrelationId = stateResponse.Headers.GetValues("X-Correlation-ID").Single();

        // Assert — запросы различимы
        Assert.NotEqual("create-req-77", stateCorrelationId);
        // Первый шаг (сбор данных) выполнен, Job перешла в Aggregating
        Assert.Equal(State.Aggregating, (await stateResponse.Content.ReadFromJsonAsync<JobResponse>())!.State);

        // Событие создания: correlation ID запроса создания + job_id
        Assert.Contains(_factory.LogCapture.Entries, e =>
            e.Text.Contains("Job created") &&
            e.Text.Contains(created.Id.ToString()) &&
            e.Text.Contains("CorrelationId=create-req-77"));

        // Фоновые события: job_id и correlation ID запроса создания
        Assert.Contains(_factory.LogCapture.Entries, e =>
            e.Text.Contains("Job execution started") &&
            e.Text.Contains(created.Id.ToString()) &&
            e.Text.Contains("CorrelationId=create-req-77"));
        Assert.Contains(_factory.LogCapture.Entries, e =>
            e.Text.Contains("Job operation completed") &&
            e.Text.Contains(created.Id.ToString()) &&
            e.Text.Contains("CorrelationId=create-req-77"));

        // Событие чтения состояния: свой correlation ID запроса + тот же job_id
        Assert.Contains(_factory.LogCapture.Entries, e =>
            e.Text.Contains("Job state read") &&
            e.Text.Contains(created.Id.ToString()) &&
            e.Text.Contains($"CorrelationId={stateCorrelationId}"));
    }

    [Fact]
    public async Task GrafanaFailure_SuccessfulAndFailedJobs_ProduceTerminalEvents()
    {
        // Arrange — Job 1: Grafana отвечает валидным контрактом (успех первого шага).
        _factory.Grafana.Enqueue(_ => Task.FromResult(
            FakeGrafanaServer.SuccessResponse((1, 1, 5), (2, 1, 5), (3, 1, 5), (4, 1, 5))));
        _factory.Grafana.RepeatLastResponse();
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        var successful = await (await client.PostAsJsonAsync("/api/job", new CreateJobRequest()))
            .Content.ReadFromJsonAsync<JobResponse>();

        // Act — успешное выполнение первого шага
        await RunWorkerStepAsync(successful!.Id);

        // Assert — события успешного выполнения: старт, успех операции, переход дальше
        Assert.Contains(_factory.LogCapture.Entries, e =>
            e.Level == LogLevel.Information &&
            e.Text.Contains("Job execution started") && e.Text.Contains(successful.Id.ToString()));
        Assert.Contains(_factory.LogCapture.Entries, e =>
            e.Text.Contains("Job operation completed") &&
            e.Text.Contains(successful.Id.ToString()) &&
            e.Text.Contains("grafana_data_collecting"));
        Assert.DoesNotContain(_factory.LogCapture.Entries, e =>
            e.Text.Contains("Job failed") && e.Text.Contains(successful.Id.ToString()));

        // Arrange — Job 2 в отдельном прогоне: fake Grafana сразу отвечает 503
        // (предусмотренный отказ внешней зависимости), очередь ответов не смешивается с успехом выше
        using var failureFactory = new ApiFactory();
        failureFactory.MigrateDatabase();
        failureFactory.Grafana.Enqueue(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        failureFactory.Grafana.RepeatLastResponse();

        var failureClient = await failureFactory.CreateAuthorizedClientAsync(
            ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        var failed = await (await failureClient.PostAsJsonAsync("/api/job", new CreateJobRequest()))
            .Content.ReadFromJsonAsync<JobResponse>();

        // Act — одно выполнение воркера: все попытки исчерпаны, Job переводится в Failed
        await RunWorkerStepAsync(failureFactory, failed!.Id);
        var finalState = await failureClient.GetFromJsonAsync<JobResponse>($"/api/job/{failed.Id}");

        // Безопасный фрагмент журнала одного отказа для отчёта (практика 7.6):
        // только идентификаторы и коды ошибок, без секретов и пользовательских данных.
        _output.WriteLine($"--- Журнал отказа Job {failed.Id} ---");
        foreach (var entry in failureFactory.LogCapture.Entries)
            _output.WriteLine(entry.ToString());

        // Assert — Job действительно упала, и журнал зафиксировал исход с кодом ошибки
        Assert.Equal(State.Failed, finalState!.State);
        Assert.Contains(failureFactory.LogCapture.Entries, e =>
            e.Level == LogLevel.Warning &&
            e.Text.Contains("Job operation failed") &&
            e.Text.Contains(failed.Id.ToString()) &&
            e.Text.Contains("ErrorCode=upstream_unavailable,"));
        Assert.Contains(failureFactory.LogCapture.Entries, e =>
            e.Level == LogLevel.Error &&
            e.Text.Contains("Job failed") &&
            e.Text.Contains(failed.Id.ToString()) &&
            e.Text.Contains("ErrorCode=upstream_unavailable,"));
    }

    [Fact]
    public async Task InvalidParameters_JobFailedEvent_HasInvalidParametersCode()
    {
        // Arrange
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        var created = await (await client.PostAsJsonAsync("/api/job", new CreateJobRequest()))
            .Content.ReadFromJsonAsync<JobResponse>();

        // Act — пустой список панелей не проходит проверку параметров Tool
        await RunWorkerStepAsync(_factory, created!.Id, CollectParameters with { PanelIds = [] });

        // Assert
        Assert.Contains(_factory.LogCapture.Entries, e =>
            e.Level == LogLevel.Error &&
            e.Text.Contains("Job failed") &&
            e.Text.Contains(created.Id.ToString()) &&
            e.Text.Contains("ErrorCode=invalid_parameters,"));
    }

    public static TheoryData<string> UnacceptableCorrelationIds => new()
    {
        new string('a', CorrelationIdMiddleware.MaxLength + 1),
        new string('a', 300), // не поместилось бы в колонку Job на 256 символов
        "id with spaces",
        "id{JobId}"
    };

    [Theory]
    [MemberData(nameof(UnacceptableCorrelationIds))]
    public async Task CreateJob_UnacceptableCorrelationId_IsReplacedWithGeneratedOne(string unacceptable)
    {
        // Arrange
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        client.DefaultRequestHeaders.Add("X-Correlation-ID", unacceptable);

        // Act
        var response = await client.PostAsJsonAsync("/api/job", new CreateJobRequest());

        // Assert — Job создана, а вместо значения клиента везде стоит ID сервера
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(Guid.TryParse(response.Headers.GetValues("X-Correlation-ID").Single(), out _));
        Assert.DoesNotContain(_factory.LogCapture.Entries, e => e.Text.Contains(unacceptable));
    }

    [Fact]
    public async Task CreateJob_CorrelationIdOfMaxLength_IsKept()
    {
        // Arrange
        var longest = new string('a', CorrelationIdMiddleware.MaxLength);
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        client.DefaultRequestHeaders.Add("X-Correlation-ID", longest);

        // Act
        var response = await client.PostAsJsonAsync("/api/job", new CreateJobRequest());

        // Assert
        Assert.Equal(longest, response.Headers.GetValues("X-Correlation-ID").Single());
    }

    [Fact]
    public void ConsoleLog_JobEvent_IsJsonWithTimeLevelAndFields()
    {
        // Arrange — форматтер, который приложение выбрало для консоли
        var selected = _factory.Services.GetRequiredService<IOptions<ConsoleLoggerOptions>>().Value.FormatterName;
        var formatter = _factory.Services.GetServices<ConsoleFormatter>().Single(f => f.Name == selected);
        var fields = new Dictionary<string, object?> { ["JobId"] = "job-1", ["ErrorCode"] = "timeout" };
        var entry = new LogEntry<IReadOnlyCollection<KeyValuePair<string, object?>>>(
            LogLevel.Error, "Test", default, fields, null, (_, _) => "Job failed: причина");
        using var writer = new StringWriter();
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        // Act
        formatter.Write(in entry, null, writer);

        // Assert
        var json = JsonDocument.Parse(writer.ToString()).RootElement;
        Assert.InRange(json.GetProperty("Timestamp").GetDateTimeOffset(), before, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal("Error", json.GetProperty("LogLevel").GetString());
        Assert.Equal("job-1", json.GetProperty("State").GetProperty("JobId").GetString());
        Assert.Equal("timeout", json.GetProperty("State").GetProperty("ErrorCode").GetString());
        Assert.Contains("причина", writer.ToString()); // кириллица не экранирована
    }

    [Fact]
    public async Task SecretsAndUserContent_NeverAppearInLogs()
    {
        // Arrange — искусственные «секрет» в теле запроса и в служебных заголовках.
        // Содержимое пользовательского документа передаём как ReportName (единственное
        // пользовательское поле запроса) и как заголовок; ни то, ни другое в журнал идти не должно.
        const string secretMarker = "SUPER-SECRET-MARKER-8f42c1";
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        client.DefaultRequestHeaders.Add("X-Correlation-ID", "secret-test-req");
        client.DefaultRequestHeaders.Add("X-User-Token", secretMarker);

        // Act
        var response = await client.PostAsJsonAsync("/api/job", new CreateJobRequest { ReportName = secretMarker });
        var created = await response.Content.ReadFromJsonAsync<JobResponse>();
        await client.GetAsync($"/api/job/{created!.Id}");

        // Assert — ни тело запроса, ни содержимое заголовков не попали в журнал
        Assert.All(_factory.LogCapture.Entries, entry =>
            Assert.DoesNotContain(secretMarker, entry.Text));
    }

    /// <summary>Один шаг воркера: scope, загрузка Job из БД, выполнение следующей операции.</summary>
    private Task RunWorkerStepAsync(Guid jobId) => RunWorkerStepAsync(_factory, jobId);

    private static async Task RunWorkerStepAsync(ApiFactory factory, Guid jobId, GrafanaCollectParameters? parameters = null)
    {
        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IJobRepository>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<Dispatcher>();

        var job = await repository.GetByIdAsync(jobId);
        Assert.NotNull(job);
        if (job!.IsTerminated())
            return;

        await dispatcher.ExecuteOperationAsync(job, parameters ?? CollectParameters);
    }
}