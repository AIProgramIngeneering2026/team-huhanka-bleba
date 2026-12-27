namespace GrafanaReports.Domain.Entities;

using Enums;

/// <summary>
/// Окончательное решение оператора по предложению агента.
/// Хранится отдельно от ответа агента. Первое сохранённое решение окончательно:
/// повтор того же запроса (то же решение и комментарий) возвращает сохранённые
/// данные, изменение выбора или комментария даёт конфликт.
/// Уникальный индекс по <see cref="SuggestionId"/> в БД защищает от записи двух
/// решений одновременно.
/// </summary>
public class JobSuggestionDecision
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public Guid SuggestionId { get; init; }

    /// <summary>Принять или отклонить совет.</summary>
    public SuggestionDecisionType Decision { get; init; }

    /// <summary>Краткое объяснение выбора оператора (обязательное, непустое).</summary>
    public string Comment { get; init; } = string.Empty;

    /// <summary>Серверное время решения (UTC).</summary>
    public DateTime DecidedAt { get; init; } = DateTime.UtcNow;

    /// <summary>Пользователь, принявший решение (из JWT).</summary>
    public Guid DecidedByUserId { get; init; }
}