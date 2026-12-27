using GrafanaReports.Application;
using GrafanaReports.Domain;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Exceptions;
using GrafanaReports.Domain.Observability;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Domain.Tools;
using GrafanaReports.Infrastructure.Data.Repository;
using Microsoft.Extensions.Logging.Abstractions;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Логика сценария «агент предлагает — оператор решает» на in-memory хранилищах:
/// состояние Job проверяется до вызова агента, предложение одно на Job,
/// решение окончательно, повтор идемпотентен, сбой агента не сохраняет предложение.
/// </summary>
public class JobAnalysisServiceTests
{
    private readonly IJobRepository _jobRepository = new InMemoryJobRepository();
    private readonly InMemoryJobSuggestionRepository _suggestionRepository = new();
    private readonly MockJobAnalysisTool _agent = new();
    private readonly JobAnalysisService _service;

    public JobAnalysisServiceTests()
    {
        var registry = new Registry();
        registry.Register(_agent);
        _service = new JobAnalysisService(
            _jobRepository,
            _suggestionRepository,
            registry,
            new CorrelationContext(),
            NullLogger<JobAnalysisService>.Instance);
    }

    private async Task<Job> AddCompletedJob(State finalState, string? lastOperation = null)
    {
        var job = new Job();
        // Легальный путь переходов до терминального состояния.
        if (finalState == State.Failed)
        {
            job.Transition(State.Collecting);
            job.Transition(State.Failed);
        }
        else
        {
            job.Transition(State.Collecting);
            job.Transition(State.Aggregating);
            job.Transition(State.Rendering);
            job.Transition(State.Delivering);
            job.Transition(State.Delivered);
        }
        job.LastExecutedOperationName = lastOperation;
        await _jobRepository.AddAsync(job);
        return job;
    }

    [Fact]
    public async Task RequestAnalysis_FailedJob_SavesSuggestionFromValidAgentAnswer()
    {
        var job = await AddCompletedJob(State.Failed);

        var (suggestion, created) = await _service.RequestAnalysisAsync(job.Id);

        Assert.True(created);
        Assert.Equal(job.Id, suggestion.JobId);
        Assert.Equal(SuggestionStatus.AwaitingDecision, suggestion.Status);
        Assert.Equal(SuggestionAction.RetryDataCollection, suggestion.Action);
        Assert.False(string.IsNullOrWhiteSpace(suggestion.Reason));
        Assert.InRange(suggestion.Confidence, 0.0, 1.0);
        Assert.Contains("\"field\":\"state\"", suggestion.EvidenceJson);
        Assert.Equal(1, _agent.CallCount);
    }

    [Fact]
    public async Task RequestAnalysis_RepeatedCall_ReturnsSameSuggestionWithoutNewAgentCall()
    {
        var job = await AddCompletedJob(State.Delivered, "report_delivering");

        var first = await _service.RequestAnalysisAsync(job.Id);
        var second = await _service.RequestAnalysisAsync(job.Id);

        Assert.True(first.Created);
        Assert.False(second.Created);
        Assert.Equal(first.Suggestion.Id, second.Suggestion.Id);
        Assert.Equal(1, _agent.CallCount);
    }

    [Fact]
    public async Task RequestAnalysis_RunningJob_ThrowsBeforeAgentCall()
    {
        var job = new Job(); // Scheduled — ещё не завершена
        await _jobRepository.AddAsync(job);

        var ex = await Assert.ThrowsAsync<JobAnalysisException>(
            () => _service.RequestAnalysisAsync(job.Id));

        Assert.Equal("job_not_completed", ex.ErrorCode);
        Assert.Equal(0, _agent.CallCount);
    }

    [Fact]
    public async Task RequestAnalysis_UnknownJob_ThrowsJobNotFound()
    {
        var ex = await Assert.ThrowsAsync<JobAnalysisException>(
            () => _service.RequestAnalysisAsync(Guid.NewGuid()));

        Assert.Equal("job_not_found", ex.ErrorCode);
        Assert.Equal(0, _agent.CallCount);
    }

    [Fact]
    public async Task RequestAnalysis_AgentTimeout_DoesNotSaveSuggestion_AndRecoversAfterFix()
    {
        var job = await AddCompletedJob(State.Failed);
        _agent.Mode = AgentMode.Timeout;

        var timeout = await Assert.ThrowsAsync<JobAnalysisException>(
            () => _service.RequestAnalysisAsync(job.Id));
        Assert.Equal("agent_timeout", timeout.ErrorCode);
        Assert.Null(await _suggestionRepository.GetByJobIdAsync(job.Id));

        // После устранения сбоя анализ можно запросить снова.
        _agent.Mode = AgentMode.Valid;
        var (suggestion, created) = await _service.RequestAnalysisAsync(job.Id);
        Assert.True(created);
    }

    [Theory]
    [InlineData(AgentMode.InvalidAction)]
    [InlineData(AgentMode.FabricatedEvidence)]
    [InlineData(AgentMode.ConfidenceAboveOne)]
    [InlineData(AgentMode.InjectedDecision)]
    public async Task RequestAnalysis_InvalidAgentAnswer_IsRejectedAndNotSaved(AgentMode mode)
    {
        var job = await AddCompletedJob(State.Failed);
        _agent.Mode = mode;

        var ex = await Assert.ThrowsAsync<JobAnalysisException>(
            () => _service.RequestAnalysisAsync(job.Id));

        Assert.Equal("invalid_agent_response", ex.ErrorCode);
        Assert.Null(await _suggestionRepository.GetByJobIdAsync(job.Id));
    }

    [Fact]
    public async Task Decide_WithoutSuggestion_ThrowsSuggestionNotFound()
    {
        var job = await AddCompletedJob(State.Failed);

        var ex = await Assert.ThrowsAsync<JobAnalysisException>(
            () => _service.DecideAsync(job.Id, Guid.NewGuid(), SuggestionDecisionType.Accept, "причина", Guid.NewGuid()));

        Assert.Equal("suggestion_not_found", ex.ErrorCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Decide_EmptyComment_ThrowsInvalidComment(string comment)
    {
        var job = await AddCompletedJob(State.Failed);
        var (suggestion, _) = await _service.RequestAnalysisAsync(job.Id);

        var ex = await Assert.ThrowsAsync<JobAnalysisException>(
            () => _service.DecideAsync(job.Id, suggestion.Id, SuggestionDecisionType.Accept, comment, Guid.NewGuid()));

        Assert.Equal("invalid_comment", ex.ErrorCode);
    }

    [Fact]
    public async Task Decide_RepeatedSameRequest_ReturnsSavedData_AndChangeIsConflict()
    {
        var job = await AddCompletedJob(State.Failed);
        var (suggestion, _) = await _service.RequestAnalysisAsync(job.Id);
        var userId = Guid.NewGuid();

        var (first, created) = await _service.DecideAsync(
            job.Id, suggestion.Id, SuggestionDecisionType.Accept, "Сверю с журналом провайдера", userId);
        Assert.True(created);

        // Повтор того же запроса (ответ потерялся) — прежние решение, комментарий и время.
        var (repeat, repeatCreated) = await _service.DecideAsync(
            job.Id, suggestion.Id, SuggestionDecisionType.Accept, "Сверю с журналом провайдера", userId);
        Assert.False(repeatCreated);
        Assert.Equal(first.Id, repeat.Id);
        Assert.Equal(first.DecidedAt, repeat.DecidedAt);
        Assert.Equal(first.Comment, repeat.Comment);

        // Изменение комментария или выбора после записи — конфликт.
        await Assert.ThrowsAsync<JobAnalysisException>(() =>
            _service.DecideAsync(job.Id, suggestion.Id, SuggestionDecisionType.Accept, "другой комментарий", userId));
        await Assert.ThrowsAsync<JobAnalysisException>(() =>
            _service.DecideAsync(job.Id, suggestion.Id, SuggestionDecisionType.Reject, "Сверю с журналом провайдера", userId));
    }

    [Fact]
    public async Task Decide_SuggestionOfOtherJob_ThrowsSuggestionNotFound()
    {
        var job1 = await AddCompletedJob(State.Failed);
        var job2 = await AddCompletedJob(State.Failed);
        var (suggestion, _) = await _service.RequestAnalysisAsync(job1.Id);

        var ex = await Assert.ThrowsAsync<JobAnalysisException>(
            () => _service.DecideAsync(job2.Id, suggestion.Id, SuggestionDecisionType.Accept, "причина", Guid.NewGuid()));

        Assert.Equal("suggestion_not_found", ex.ErrorCode);
    }

    [Fact]
    public async Task Analysis_DoesNotChangeJob_StateOrHistory()
    {
        var job = await AddCompletedJob(State.Failed);
        await _service.RequestAnalysisAsync(job.Id);
        var (suggestion, _) = await _service.RequestAnalysisAsync(job.Id);
        await _service.DecideAsync(job.Id, suggestion.Id, SuggestionDecisionType.Reject, "не подходит", Guid.NewGuid());

        var unchanged = await _jobRepository.GetByIdAsync(job.Id);
        Assert.Equal(State.Failed, unchanged!.State);
        Assert.Null(unchanged.LastExecutedOperationName);
    }
}