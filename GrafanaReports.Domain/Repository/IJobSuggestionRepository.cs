using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain.Repository;

/// <summary>
/// Хранение предложений агента и решений оператора. Реализации: EF (Infrastructure)
/// и in-memory (тесты). Уникальность обеспечивается индексами: одно предложение
/// на Job, одно решение на предложение.
/// </summary>
public interface IJobSuggestionRepository
{
    /// <summary>Сохранить предложение. Бросает DuplicateRecordException при конфликте по JobId.</summary>
    Task<JobSuggestion> AddAsync(JobSuggestion suggestion, CancellationToken cancellationToken = default);

    /// <summary>Предложение по Job или null, если анализа ещё не было.</summary>
    Task<JobSuggestion?> GetByJobIdAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>Предложение по ID или null.</summary>
    Task<JobSuggestion?> GetByIdAsync(Guid suggestionId, CancellationToken cancellationToken = default);

    /// <summary>Сохранить решение и перевести предложение в принятое/отклонённое.
    /// Бросает DuplicateRecordException, если решение уже записано.</summary>
    Task<JobSuggestionDecision> AddDecisionAsync(
        JobSuggestionDecision decision, CancellationToken cancellationToken = default);

    /// <summary>Решение по предложению или null, если решения ещё нет.</summary>
    Task<JobSuggestionDecision?> GetDecisionAsync(
        Guid suggestionId, CancellationToken cancellationToken = default);
}