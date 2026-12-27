namespace GrafanaReports.Domain.Enums;

/// <summary>
/// Статус предложения агента. Первое решение оператора окончательно:
/// после него статус не меняется (повтор того же решения идемпотентен,
/// изменение — конфликт).
/// </summary>
public enum SuggestionStatus
{
    /// <summary>Предложение сохранено, ждёт решения дежурного.</summary>
    AwaitingDecision,

    /// <summary>Оператор принял совет.</summary>
    Accepted,

    /// <summary>Оператор отклонил совет.</summary>
    Rejected
}