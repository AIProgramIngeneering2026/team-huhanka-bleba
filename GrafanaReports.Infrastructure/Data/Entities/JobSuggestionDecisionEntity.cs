using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;

namespace GrafanaReports.Infrastructure.Data.Entities;

/// <summary>
/// Хранимая сущность решения оператора. Уникальный индекс по SuggestionId:
/// первое решение окончательно, конкурентная запись второй получает конфликт БД.
/// </summary>
public class JobSuggestionDecisionEntity
{
    public Guid Id { get; set; }
    public Guid SuggestionId { get; set; }
    public SuggestionDecisionType Decision { get; set; }
    public string Comment { get; set; } = string.Empty;
    public DateTime DecidedAt { get; set; }
    public Guid DecidedByUserId { get; set; }

    public JobSuggestionDecision ToDomain() => new()
    {
        Id = Id,
        SuggestionId = SuggestionId,
        Decision = Decision,
        Comment = Comment,
        DecidedAt = DecidedAt,
        DecidedByUserId = DecidedByUserId
    };

    public static JobSuggestionDecisionEntity FromDomain(JobSuggestionDecision domain) => new()
    {
        Id = domain.Id,
        SuggestionId = domain.SuggestionId,
        Decision = domain.Decision,
        Comment = domain.Comment,
        DecidedAt = domain.DecidedAt,
        DecidedByUserId = domain.DecidedByUserId
    };
}