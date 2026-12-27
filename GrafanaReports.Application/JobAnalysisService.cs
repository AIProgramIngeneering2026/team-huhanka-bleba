using GrafanaReports.Domain;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Exceptions;
using GrafanaReports.Domain.Observability;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Domain.Tools;
using Microsoft.Extensions.Logging;

namespace GrafanaReports.Application;

/// <summary>
/// Сценарий «агент предлагает — оператор решает» (практика 8):
///   1. запрос анализа завершённой Job — сервис сам формирует разрешённый
///      контекст, вызывает mock-агента и проверяет его ответ до сохранения;
///   2. чтение предложения и решения по Job;
///   3. запись окончательного решения оператора с обязательным комментарием.
/// Сервис не выполняет предложенное действие, не перезапускает Job и не меняет
/// его исход — Job остаётся в своём терминальном состоянии с прежней историей.
/// </summary>
public sealed class JobAnalysisService
{
    private readonly IJobRepository _jobRepository;
    private readonly IJobSuggestionRepository _suggestionRepository;
    private readonly Registry _registry;
    private readonly ICorrelationContext _correlation;
    private readonly ILogger<JobAnalysisService> _logger;

    public JobAnalysisService(
        IJobRepository jobRepository,
        IJobSuggestionRepository suggestionRepository,
        Registry registry,
        ICorrelationContext correlation,
        ILogger<JobAnalysisService> logger)
    {
        _jobRepository = jobRepository;
        _suggestionRepository = suggestionRepository;
        _registry = registry;
        _correlation = correlation;
        _logger = logger;
    }

    /// <summary>
    /// Запрос анализа завершённой Job. Права на Job проверяет вызывающая сторона
    /// (контроллер, через Job.HasAccess); здесь проверяется состояние Job — до
    /// вызова агента. Для одной Job хранится одно принятое системой предложение:
    /// повторный запрос возвращает сохранённое, агент повторно не вызывается.
    /// </summary>
    public async Task<(JobSuggestion Suggestion, bool Created)> RequestAnalysisAsync(
        Guid jobId, CancellationToken cancellationToken = default)
    {
        var job = await _jobRepository.GetByIdAsync(jobId, cancellationToken);
        if (job is null)
            throw new JobAnalysisException("job_not_found", $"Job '{jobId}' не найдена.");

        if (!job.IsTerminated())
        {
            // Анализ запускается только по завершённой попытке: выполняющийся Job
            // ещё не имеет разбираемого результата. Ошибка — до вызова агента.
            throw new JobAnalysisException(
                "job_not_completed",
                $"Job '{jobId}' ещё не завершена (состояние '{job.State}').");
        }

        var existing = await _suggestionRepository.GetByJobIdAsync(jobId, cancellationToken);
        if (existing is not null)
            return (existing, false);

        // Контекст по белому списку полей: без OwnerId, correlation ID создания,
        // секретов и данных пользовательских документов.
        var context = new JobAnalysisContext(
            job.Id,
            job.State.ToString(),
            job.LastExecutedOperationName,
            job.IsCompleted() ? "success" : "error");

        var tool = _registry.GetTool(MockJobAnalysisTool.Operation);

        ToolResult result;
        try
        {
            result = await tool.ExecuteAsync(context, cancellationToken);
        }
        catch (Exception ex) when (ex is TimeoutException
                                   or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.SuggestionRejected(jobId, _correlation.CorrelationId,
                "agent_timeout", "агент анализа не ответил вовремя");
            throw new JobAnalysisException(
                "agent_timeout",
                "Агент анализа не ответил вовремя. Исходный результат Job доступен для ручного разбора.");
        }
        catch (Exception ex) when (ex is not JobAnalysisException)
        {
            _logger.SuggestionRejected(jobId, _correlation.CorrelationId,
                "agent_error", $"сбой агента: {ex.GetType().Name}");
            throw new JobAnalysisException(
                "agent_error",
                "Агент анализа недоступен. Исходный результат Job доступен для ручного разбора.");
        }

        if (result is not { Success: true } || result.Data is not string proposalJson)
        {
            _logger.SuggestionRejected(jobId, _correlation.CorrelationId,
                "invalid_agent_response", "агент вернул ошибку выполнения");
            throw new JobAnalysisException(
                "invalid_agent_response",
                "Агент анализа вернул ошибку. Предложение не сохранено.");
        }

        // Проверка ответа до сохранения: схема, допустимое действие, диапазон
        // уверенности и совпадение каждого факта с переданными данными.
        var validation = JobAnalysisValidator.Validate(proposalJson, context);
        if (!validation.IsValid || validation.Proposal is null)
        {
            _logger.SuggestionRejected(jobId, _correlation.CorrelationId,
                "invalid_agent_response", validation.RejectionReason ?? "неизвестная причина");
            throw new JobAnalysisException(
                "invalid_agent_response",
                $"Ответ агента не прошёл проверку: {validation.RejectionReason}. Предложение не сохранено.");
        }

        var proposal = validation.Proposal;
        var suggestion = new JobSuggestion
        {
            JobId = jobId,
            Action = proposal.Action,
            Reason = proposal.Reason,
            EvidenceJson = JobAnalysisValidator.SerializeEvidence(proposal.Evidence),
            Confidence = proposal.Confidence,
            Status = SuggestionStatus.AwaitingDecision,
            CreatedAt = DateTime.UtcNow,
            CreatedCorrelationId = _correlation.CorrelationId
        };

        try
        {
            await _suggestionRepository.AddAsync(suggestion, cancellationToken);
        }
        catch (DuplicateRecordException)
        {
            // Конкурентный запрос анализа той же попытки: второй клиент получает
            // уже сохранённое предложение (тот же ID и содержание).
            var winner = await _suggestionRepository.GetByJobIdAsync(jobId, cancellationToken);
            return (winner ?? throw new JobAnalysisException(
                "agent_error", "Предложение не сохранено из-за конфликта записи."), false);
        }

        _logger.SuggestionRequested(jobId, suggestion.Id, proposal.Action.ToString(), _correlation.CorrelationId);
        return (suggestion, true);
    }

    /// <summary>Чтение предложения и решения по Job (в том числе после перезапуска).</summary>
    public async Task<(JobSuggestion? Suggestion, JobSuggestionDecision? Decision)> GetAnalysisAsync(
        Guid jobId, CancellationToken cancellationToken = default)
    {
        var suggestion = await _suggestionRepository.GetByJobIdAsync(jobId, cancellationToken);
        if (suggestion is null)
            return (null, null);
        var decision = await _suggestionRepository.GetDecisionAsync(suggestion.Id, cancellationToken);
        return (suggestion, decision);
    }

    /// <summary>
    /// Запись решения оператора. Комментарий обязателен и непустой. До появления
    /// предложения решение записать нельзя. Первое сохранённое решение окончательно:
    /// повтор того же запроса возвращает сохранённые данные, изменение выбора
    /// или комментария — конфликт.
    /// </summary>
    public async Task<(JobSuggestionDecision Decision, bool Created)> DecideAsync(
        Guid jobId,
        Guid suggestionId,
        SuggestionDecisionType decision,
        string comment,
        Guid decidedByUserId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(comment))
            throw new JobAnalysisException("invalid_comment", "Комментарий оператора обязателен.");

        var suggestion = await _suggestionRepository.GetByIdAsync(suggestionId, cancellationToken);
        if (suggestion is null || suggestion.JobId != jobId)
            throw new JobAnalysisException(
                "suggestion_not_found",
                $"Предложение '{suggestionId}' для Job '{jobId}' не найдено.");

        var existing = await _suggestionRepository.GetDecisionAsync(suggestionId, cancellationToken);
        if (existing is not null)
        {
            if (existing.Decision == decision && existing.Comment == comment)
            {
                // Ответ на запись решения потерян: повтор того же запроса
                // возвращает прежние решение, комментарий и время.
                return (existing, false);
            }

            _logger.SuggestionRejected(jobId, _correlation.CorrelationId,
                "decision_conflict", "решение по предложению уже записано");
            throw new JobAnalysisException(
                "decision_conflict",
                "Решение по этому предложению уже записано и окончательно.");
        }

        var newDecision = new JobSuggestionDecision
        {
            SuggestionId = suggestionId,
            Decision = decision,
            Comment = comment,
            DecidedAt = DateTime.UtcNow,
            DecidedByUserId = decidedByUserId
        };

        try
        {
            await _suggestionRepository.AddDecisionAsync(newDecision, cancellationToken);
        }
        catch (DuplicateRecordException)
        {
            // Конкурентная запись решения: побеждает первая записанная.
            var winner = await _suggestionRepository.GetDecisionAsync(suggestionId, cancellationToken);
            if (winner is not null && winner.Decision == decision && winner.Comment == comment)
                return (winner, false);

            _logger.SuggestionRejected(jobId, _correlation.CorrelationId,
                "decision_conflict", "конкурентная запись противоположного решения");
            throw new JobAnalysisException(
                "decision_conflict",
                "Решение по этому предложению уже записано другим оператором.");
        }

        _logger.SuggestionDecisionSaved(
            jobId, suggestionId, decision.ToString(), _correlation.CorrelationId);
        return (newDecision, true);
    }
}