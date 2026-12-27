using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Exceptions;
using GrafanaReports.Domain.Repository;

namespace GrafanaReports.Infrastructure.Data.Repository;

/// <summary>
/// In-memory хранилище предложений и решений — для юнит-тестов сервиса анализа,
/// без БД. Повторяет семантику EF-реализации: уникальность по JobId и SuggestionId,
/// DuplicateRecordException при конфликте.
/// </summary>
public class InMemoryJobSuggestionRepository : IJobSuggestionRepository
{
    private readonly Dictionary<Guid, JobSuggestion> _suggestions = new();
    private readonly Dictionary<Guid, JobSuggestionDecision> _decisions = new();
    private readonly object _lock = new();

    public Task<JobSuggestion> AddAsync(JobSuggestion suggestion, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (_suggestions.Values.Any(s => s.JobId == suggestion.JobId))
                throw new DuplicateRecordException("suggestion", "Предложение для этой Job уже сохранено.");
            _suggestions[suggestion.Id] = suggestion;
        }
        return Task.FromResult(suggestion);
    }

    public Task<JobSuggestion?> GetByJobIdAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
            return Task.FromResult(_suggestions.Values.FirstOrDefault(s => s.JobId == jobId));
    }

    public Task<JobSuggestion?> GetByIdAsync(Guid suggestionId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
            return Task.FromResult(_suggestions.GetValueOrDefault(suggestionId));
    }

    public Task<JobSuggestionDecision> AddDecisionAsync(
        JobSuggestionDecision decision, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (_decisions.ContainsKey(decision.SuggestionId))
                throw new DuplicateRecordException("decision", "Решение уже записано.");
            _decisions[decision.SuggestionId] = decision;
        }
        return Task.FromResult(decision);
    }

    public Task<JobSuggestionDecision?> GetDecisionAsync(
        Guid suggestionId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
            return Task.FromResult(_decisions.GetValueOrDefault(suggestionId));
    }
}