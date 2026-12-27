using System.Net;
using System.Net.Http.Json;
using GrafanaReports.API.Dtos;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Infrastructure.Data;
using GrafanaReports.Infrastructure.Data.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Практика 8.4: миграция AddJobAnalysis накладывается на БД с завершённой Job
/// «предыдущей версии». Старый клиент читает прежний результат без изменений,
/// у задания ещё нет рекомендации; после записи предложения и решения и
/// «перезапуска» (вторая фабрика на той же БД) видны обе записи и серверное время.
/// </summary>
public sealed class JobAnalysisMigrationTests : IDisposable
{
    // Идентификатор администратора из сида пользователей — владелец «старой» Job.
    private static readonly Guid AdminUserId = Guid.Parse("A1B2C3D4-E5F6-7890-ABCD-EF1234567890");

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ApiFactory _firstRun;
    private readonly ApiFactory _secondRun;
    private readonly Guid _oldJobId;

    public JobAnalysisMigrationTests()
    {
        // «База предыдущей версии»: миграции накатаны, есть завершённая Job.
        _firstRun = new ApiFactory(_connection);
        _firstRun.MigrateDatabase();
        _oldJobId = InsertCompletedJobOfPreviousVersion();

        // Миграция AddJobAnalysis применена (стартовые миграции наложила фабрика);
        // существующие данные не изменены.
        using (var scope = _firstRun.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Contains("20261221081957_AddJobAnalysis", context.Database.GetAppliedMigrations());
            Assert.Empty(context.Database.GetPendingMigrations());
        }

        // «Перезапуск приложения»: вторая фабрика на той же БД.
        _secondRun = new ApiFactory(_connection);
    }

    public void Dispose()
    {
        _secondRun.Dispose();
        _firstRun.Dispose();
        _connection.Dispose();
    }

    /// <summary>Завершённая Job, созданная «до обновления» — напрямую в БД, без анализа.</summary>
    private Guid InsertCompletedJobOfPreviousVersion()
    {
        using var scope = _firstRun.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = new JobEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = AdminUserId,
            State = State.Delivered,
            LastExecutedOperationName = "report_delivering",
            Strategy = JobStrategy.CreateReportDefault()
        };
        context.Jobs.Add(job);
        context.JobExecutionHistories.Add(new JobExecutionHistoryEntity
        {
            JobId = job.Id,
            OperationName = "report_delivering",
            Success = true,
            AttemptNumber = 1
        });
        context.SaveChanges();
        return job.Id;
    }

    [Fact]
    public async Task OldClient_BeforeAndAfterMigrationAndRestart_ReadsSameUnchangedResult()
    {
        // 1) Старый клиент читает прежний результат до любых изменений.
        var clientBefore = await _firstRun.CreateAuthorizedClientAsync(
            ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        var jobBefore = await clientBefore.GetFromJsonAsync<JobResponse>($"/api/job/{_oldJobId}");
        Assert.Equal(State.Delivered, jobBefore!.State);
        Assert.Equal(_oldJobId, jobBefore.Id);

        // 2) Миграция применена, но у задания ещё нет рекомендации.
        var analysisBefore = await clientBefore.GetAsync($"/api/job/{_oldJobId}/analysis");
        Assert.Equal(HttpStatusCode.NotFound, analysisBefore.StatusCode);

        // 3) Оператор получает предложение и записывает решение с комментарием.
        var suggestionResponse = await clientBefore.PostAsJsonAsync($"/api/job/{_oldJobId}/analysis", new { });
        Assert.Equal(HttpStatusCode.Created, suggestionResponse.StatusCode);
        var suggestion = await suggestionResponse.Content.ReadFromJsonAsync<SuggestionResponse>();

        var decisionResponse = await clientBefore.PostAsJsonAsync($"/api/job/{_oldJobId}/analysis/decision", new
        {
            suggestionId = suggestion!.Id,
            decision = "accept",
            comment = "Сверю с журналом провайдера"
        });
        Assert.Equal(HttpStatusCode.Created, decisionResponse.StatusCode);
        var decision = await decisionResponse.Content.ReadFromJsonAsync<DecisionResponse>();

        // 4) «Перезапуск»: старым клиентом читаются исходный результат, предложение и решение.
        var clientAfter = await _secondRun.CreateAuthorizedClientAsync(
            ApiFactory.AdminUsername, ApiFactory.AdminPassword);
        var jobAfter = await clientAfter.GetFromJsonAsync<JobResponse>($"/api/job/{_oldJobId}");
        var analysisAfter = await clientAfter.GetFromJsonAsync<AnalysisResponse>($"/api/job/{_oldJobId}/analysis");

        // Сравнение чтения старого клиента до обновления и после перезапуска: идентично.
        Assert.Equal(jobBefore.State, jobAfter!.State);
        Assert.Equal(jobBefore.Id, jobAfter.Id);

        Assert.Equal(suggestion.Id, analysisAfter!.Suggestion!.Id);
        Assert.Equal("Accepted", analysisAfter.Suggestion.Status);
        Assert.Equal(decision!.Id, analysisAfter.Decision!.Id);
        Assert.Equal("accept", analysisAfter.Decision.Decision);
        Assert.Equal("Сверю с журналом провайдера", analysisAfter.Decision.Comment);
        Assert.NotEqual(default, analysisAfter.Decision.DecidedAt);

        // Исходная Job не изменилась: принятие совета не перезапускает и не меняет её.
        using var scope = _secondRun.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await context.Jobs.AsNoTracking().SingleAsync(j => j.Id == _oldJobId);
        Assert.Equal(State.Delivered, stored.State);
    }
}



