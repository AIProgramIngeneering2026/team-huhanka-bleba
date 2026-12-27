namespace GrafanaReports.Domain.Entities;

using Enums;

/// <summary>
/// Предложение следующего шага, которое mock-агент сформировал по завершённой Job.
/// Сохраняется только после проверки ответа (схема, допустимое действие,
/// уверенность, совпадение фактов с контекстом). Статус — «ожидает решения»,
/// пока оператор не записал решение (<see cref="JobSuggestionDecision"/>).
/// На одну Job хранится одно принятое системой предложение (уникальный JobId);
/// новые попытки с тем же ID Job проектом не поддерживаются — терминальное
/// состояние конечное, поэтому анализ привязан к Job целиком, а AttemptNumber
/// сохранён на будущее.
/// </summary>
public class JobSuggestion
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Job, по результату которой построен совет.</summary>
    public Guid JobId { get; init; }

    /// <summary>Номер попыток, проанализированных по Job (информационно; см. комментарий выше).</summary>
    public int AttemptNumber { get; init; } = 1;

    /// <summary>Рекомендация из закрытого перечня <see cref="SuggestionAction"/>.</summary>
    public SuggestionAction Action { get; init; }

    /// <summary>Обоснование совета от агента (непустое, проверено валидатором).</summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>
    /// Факты, на которых основан совет: JSON-массив [{"field": ..., "value": ...}].
    /// Каждый факт сверен с переданным агенту контекстом до сохранения.
    /// </summary>
    public string EvidenceJson { get; init; } = "[]";

    /// <summary>Уверенность агента, [0, 1]. Даже при 1.0 решение принимает человек.</summary>
    public double Confidence { get; init; }

    /// <summary>Статус: ожидает решения / принято / отклонено.</summary>
    public SuggestionStatus Status { get; set; } = SuggestionStatus.AwaitingDecision;

    /// <summary>Момент сохранения предложения (UTC, серверное время).</summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>Correlation ID запроса, вызвавшего анализ (для журнала).</summary>
    public string? CreatedCorrelationId { get; init; }
}