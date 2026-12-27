using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;

namespace GrafanaReports.Infrastructure.Data.Entities;

/// <summary>
/// Хранимая сущность предложения агента (практика 8). Уникальный индекс по JobId —
/// одно принятое системой предложение на Job; гонку двух запросов анализа
/// закрывает ограничение БД, а не блокировка в коде.
/// </summary>
public class JobSuggestionEntity
{
    public Guid Id { get; set; }
    public Guid JobId { get; set; }
    public int AttemptNumber { get; set; }
    public SuggestionAction Action { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string EvidenceJson { get; set; } = "[]";
    public double Confidence { get; set; }
    public SuggestionStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedCorrelationId { get; set; }

    public JobSuggestion ToDomain() => new()
    {
        Id = Id,
        JobId = JobId,
        AttemptNumber = AttemptNumber,
        Action = Action,
        Reason = Reason,
        EvidenceJson = EvidenceJson,
        Confidence = Confidence,
        Status = Status,
        CreatedAt = CreatedAt,
        CreatedCorrelationId = CreatedCorrelationId
    };

    public static JobSuggestionEntity FromDomain(JobSuggestion domain) => new()
    {
        Id = domain.Id,
        JobId = domain.JobId,
        AttemptNumber = domain.AttemptNumber,
        Action = domain.Action,
        Reason = domain.Reason,
        EvidenceJson = domain.EvidenceJson,
        Confidence = domain.Confidence,
        Status = domain.Status,
        CreatedAt = domain.CreatedAt,
        CreatedCorrelationId = domain.CreatedCorrelationId
    };
}