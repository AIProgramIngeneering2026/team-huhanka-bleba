namespace GrafanaReports.Domain.Enums;

/// <summary>
/// Решение оператора по предложению агента. Принятие фиксирует согласие
/// с рекомендацией и не запускает никаких действий.
/// </summary>
public enum SuggestionDecisionType
{
    Accept,
    Reject
}