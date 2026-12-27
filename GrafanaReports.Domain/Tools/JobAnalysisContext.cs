namespace GrafanaReports.Domain.Tools;

/// <summary>
/// Контекст анализа завершённой Job — единственные данные, которые сервис
/// передаёт агенту. Формируется по белому списку полей Job
/// (см. docs/practice8-plan.md): без OwnerId, correlation ID, секретов,
/// данных панелей Grafana и содержимого отчётов.
/// </summary>
/// <param name="JobId">Идентификатор завершённой Job.</param>
/// <param name="State">Терминальное состояние Job (Delivered/Failed/...).</param>
/// <param name="LastOperation">Последняя успешно выполненная операция или null.</param>
/// <param name="Outcome">Итог: "success" (доставлен) или "error" (иной терминал).</param>
public sealed record JobAnalysisContext(
    Guid JobId,
    string State,
    string? LastOperation,
    string Outcome)
{
    /// <summary>
    /// Разрешённые факты контекста для сверки evidence-ответа агента:
    /// поле → значение как строка. Поля со значением null в словарь не входят —
    /// сослаться на них в evidence нельзя.
    /// </summary>
    public IReadOnlyDictionary<string, string> ToFactDictionary()
    {
        var facts = new Dictionary<string, string>
        {
            ["job_id"] = JobId.ToString(),
            ["state"] = State,
            ["outcome"] = Outcome
        };
        if (!string.IsNullOrEmpty(LastOperation))
            facts["last_operation"] = LastOperation;
        return facts;
    }
}