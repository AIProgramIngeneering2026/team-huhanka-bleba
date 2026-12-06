using System.Net;
using System.Net.Http.Json;
using GrafanaReports.API.Dtos;
using GrafanaReports.Domain;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Repository;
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
    private readonly ApiFactory _factory = new();

    public JobLifecycleTests() => _factory.MigrateDatabase();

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
        Assert.Equal(State.Collecting, job.State); // ВРЕМЕННО: проверка, что красный CI блокирует merge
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
        var steps = await RunWorkerUntilTerminalAsync(created!.Id);

        // Assert
        var finished = await client.GetFromJsonAsync<JobResponse>($"/api/job/{created.Id}");
        Assert.Equal(State.Delivered, finished!.State);
        Assert.Equal(4, steps);

        var active = await client.GetFromJsonAsync<List<JobResponse>>("/api/job");
        Assert.DoesNotContain(active!, j => j.Id == created.Id);

        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var history = await context.JobExecutionHistories.Where(h => h.JobId == created.Id).ToListAsync();
        Assert.All(history, h => Assert.True(h.Success));
        Assert.Equal(
            new[] { "grafana_data_collecting", "pdf_report_rendering", "point_data_aggregating", "report_delivering" },
            history.Select(h => h.OperationName).Order().ToArray());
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

        await dispatcher.ExecuteOperationAsync(job);
        return true;
    }

    private async Task<int> RunWorkerUntilTerminalAsync(Guid jobId)
    {
        const int maxSteps = 20;
        for (var steps = 0; steps < maxSteps; steps++)
        {
            if (!await RunWorkerStepAsync(jobId))
                return steps;
        }

        throw new InvalidOperationException($"Job {jobId} не дошёл до финального состояния за {maxSteps} шагов");
    }
}
