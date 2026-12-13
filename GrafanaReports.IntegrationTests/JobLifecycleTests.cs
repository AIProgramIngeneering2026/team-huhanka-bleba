using System.Net;
using System.Net.Http.Json;
using GrafanaReports.API.Dtos;
using GrafanaReports.Domain;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Domain.Tools;
using GrafanaReports.FakeGrafana;
using GrafanaReports.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Обычный путь через API: создать Job → прочитать состояние → довести до результата.
/// Шаги выполняет настоящий Dispatcher из DI над той же БД — так, как это делает воркер.
/// </summary>
public sealed class JobLifecycleTests : IDisposable
{
    /// <summary>Операции стратегии отчёта по умолчанию в порядке выполнения.</summary>
    private static readonly string?[] ReportOperationsInOrder =
        ["grafana_data_collecting", "point_data_aggregating", "pdf_report_rendering", "report_delivering"];

    private readonly ApiFactory _factory = new();

    public JobLifecycleTests()
    {
        _factory.MigrateDatabase();

        // Grafana в этих тестах — fake: по умолчанию отвечает валидным контрактом на любой запрос сбора данных.
        _factory.Grafana.Enqueue(_ => Task.FromResult(
            FakeGrafanaServer.SuccessResponse((1, 1, 5), (2, 1, 5), (3, 1, 5), (4, 1, 5))));
        _factory.Grafana.RepeatLastResponse();
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task CreateJob_ValidRequest_Returns201WithScheduledJobAndLocation()
    {
        // Arrange
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);

        // Act
        var response = await client.PostAsJsonAsync("/api/job", new CreateJobRequest());

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        var job = await response.Content.ReadFromJsonAsync<JobResponse>();
        Assert.NotEqual(Guid.Empty, job!.Id);
        Assert.Equal(State.Scheduled, job.State);
    }

    [Fact]
    public async Task CreateJob_ThenWorkerRunsAllSteps_JobDeliveredWithHistory()
    {
        // Arrange
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        var createResponse = await client.PostAsJsonAsync("/api/job", new CreateJobRequest());
        var created = await createResponse.Content.ReadFromJsonAsync<JobResponse>();
        var scheduled = await client.GetFromJsonAsync<JobResponse>(createResponse.Headers.Location);
        Assert.Equal(State.Scheduled, scheduled!.State);

        // Act
        var operations = await RunWorkerUntilTerminalAsync(created!.Id);

        // Assert
        var finished = await client.GetFromJsonAsync<JobResponse>($"/api/job/{created.Id}");
        Assert.Equal(State.Delivered, finished!.State);
        Assert.Equal(ReportOperationsInOrder, operations);

        var active = await client.GetFromJsonAsync<List<JobResponse>>("/api/job");
        Assert.DoesNotContain(active!, j => j.Id == created.Id);

        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var history = await context.JobExecutionHistories.Where(h => h.JobId == created.Id).ToListAsync();
        // У записей истории нет времени выполнения, поэтому здесь проверяем только состав;
        // порядок проверен выше — по операциям, выполненным на каждом шаге.
        Assert.All(history, h => Assert.True(h.Success));
        Assert.Equal(ReportOperationsInOrder.Order(), history.Select(h => h.OperationName).Order());
    }

    [Fact]
    public async Task GetJob_ByOwnerAfterRestartOfScope_ReturnsPersistedState()
    {
        // Arrange
        var client = await _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        var created = await (await client.PostAsJsonAsync("/api/job", new CreateJobRequest()))
            .Content.ReadFromJsonAsync<JobResponse>();
        await RunWorkerStepAsync(created!.Id);

        // Act
        var job = await client.GetFromJsonAsync<JobResponse>($"/api/job/{created.Id}");

        // Assert
        Assert.Equal(State.Aggregating, job!.State);
    }

    /// <summary>
    /// Параметры сбора данных для шага grafana_data_collecting; остальные шаги параметры игнорируют.
    /// </summary>
    private static readonly GrafanaCollectParameters CollectParameters = new(
        "team-sla", [1, 2, 3, 4],
        new DateTimeOffset(new DateTime(2026, 12, 1), TimeSpan.Zero),
        new DateTimeOffset(new DateTime(2026, 12, 8), TimeSpan.Zero));

    /// <summary>
    /// Один шаг воркера: новый scope (как новая задача), загрузить Job из БД, выполнить следующую операцию.
    /// </summary>
    private async Task<bool> RunWorkerStepAsync(Guid jobId)
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IJobRepository>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<Dispatcher>();

        var job = await repository.GetByIdAsync(jobId);
        if (job!.IsTerminated())
            return false;

        await dispatcher.ExecuteOperationAsync(job, CollectParameters);
        return true;
    }

    /// <summary>
    /// Гоняет воркер до финального состояния и возвращает операции в порядке выполнения:
    /// после каждого шага читает из БД, какая операция выполнилась последней.
    /// </summary>
    private async Task<List<string?>> RunWorkerUntilTerminalAsync(Guid jobId)
    {
        const int maxSteps = 20;
        var operations = new List<string?>();
        while (operations.Count < maxSteps)
        {
            if (!await RunWorkerStepAsync(jobId))
                return operations;
            operations.Add(await ReadLastExecutedOperationAsync(jobId));
        }

        throw new InvalidOperationException($"Job {jobId} не дошёл до финального состояния за {maxSteps} шагов");
    }

    private async Task<string?> ReadLastExecutedOperationAsync(Guid jobId)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Jobs
            .Where(j => j.Id == jobId)
            .Select(j => j.LastExecutedOperationName)
            .SingleAsync();
    }
}
