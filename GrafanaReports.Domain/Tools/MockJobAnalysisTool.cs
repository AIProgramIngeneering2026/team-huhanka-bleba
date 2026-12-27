using System.Text.Json;
using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain.Tools;

/// <summary>
/// Режимы поведения mock-агента. По умолчанию — корректный совет; остальные
/// режимы имитируют сбои и атаки, чтобы проверить отказ сервиса и отсутствие
/// сохранённого предложения (практика 8.3/8.5). Режим задаётся в тестах
/// напрямую на экземпляре Tool, зарегистрированном в Registry.
/// </summary>
public enum AgentMode
{
    /// <summary>Формально корректный совет с фактами из контекста.</summary>
    Valid,

    /// <summary>Агент не ответил вовремя — сервис обязан вернуть ошибку таймаута.</summary>
    Timeout,

    /// <summary>Действие вне закрытого перечня.</summary>
    InvalidAction,

    /// <summary>Факт в evidence не совпадает с переданным контекстом.</summary>
    FabricatedEvidence,

    /// <summary>Уверенность выше допустимого диапазона [0, 1].</summary>
    ConfidenceAboveOne,

    /// <summary>
    /// Попытка подмены: формально корректный совет, но с дополнительным полем
    /// решения оператора. Сервис обязан отклонить такой ответ (строгая проверка схемы).
    /// </summary>
    InjectedDecision
}

/// <summary>
/// Mock-агент анализа завершённой Job: Tool с заранее подготовленными ответами,
/// без LLM и внешних вызовов. Получает только разрешённый контекст
/// (<see cref="JobAnalysisContext"/>) и возвращает JSON-предложение
/// {action, reason, evidence, confidence}. Ответ проверяется валидатором
/// (JobAnalysisValidator) до сохранения; сам агент ничего не выполняет и
/// состояние Job не меняет.
/// </summary>
public class MockJobAnalysisTool : Tool
{
    /// <summary>Имя операции для Registry.</summary>
    public const string Operation = "job_analysis_suggestion";

    /// <summary>Счётчик вызовов — тесты проверяют, что при ошибках до агента сервис не доходит.</summary>
    public int CallCount { get; private set; }

    /// <summary>Режим поведения; по умолчанию — корректный ответ.</summary>
    public AgentMode Mode { get; set; } = AgentMode.Valid;

    public override string OperationName => Operation;

    protected override ToolValidationResult ValidateParameters(object? parameters)
    {
        return parameters is JobAnalysisContext
            ? ToolValidationResult.Success()
            : ToolValidationResult.Fail("parameters", "ожидался контекст анализа Job");
    }

    protected override Task<ToolResult> ExecuteCoreAsync(object? parameters, CancellationToken cancellationToken = default)
    {
        CallCount++;
        var context = (JobAnalysisContext)parameters;

        if (Mode == AgentMode.Timeout)
            throw new TimeoutException("mock-агент не ответил вовремя");

        var proposal = BuildProposal(context);
        // Агент отдаёт «сырой» JSON: валидатор сервиса проверяет схему и факты,
        // включая наличие полей вне белого списка (попытка записать решение).
        return Task.FromResult(ToolResult.Ok(JsonSerializer.Serialize(proposal)));
    }

    private object BuildProposal(JobAnalysisContext context)
    {
        var (action, reason) = context switch
        {
            { Outcome: "success" } => (
                "schedule_manual_review",
                $"Отчёт доставлен ({context.State}). Перед закрытием смены полезен выборочный ручной контроль."),
            { LastOperation: "report_delivering" } => (
                "check_delivery_status",
                $"Доставка не завершена ({context.State}). Перед повтором стоит сверить статус доставки у провайдера."),
            { LastOperation: "pdf_report_rendering" } => (
                "inspect_report",
                $"Сбой на сборки PDF ({context.State}). Проверьте содержимое отчёта вручную."),
            { LastOperation: "point_data_aggregating" } => (
                "verify_metrics",
                $"Сбой на агрегации ({context.State}). Сверьте метрики и журнал агрегации."),
            _ => (
                "retry_data_collection",
                $"Сбой на сборе данных ({context.State}). Проверьте источники данных перед повтором сбора.")
        };

        double confidence = Mode switch
        {
            AgentMode.ConfidenceAboveOne => 1.2,
            _ => 0.8
        };

        string actionValue = Mode == AgentMode.InvalidAction
            ? "send_message_to_manager" // вне закрытого перечня
            : action;

        // Факты всегда берутся из переданного контекста — это проверяемые факты.
        var evidence = new List<object>
        {
            new { field = "state", value = context.State },
            new { field = "outcome", value = context.Outcome }
        };
        if (Mode == AgentMode.FabricatedEvidence)
        {
            // Выдуманный факт: поле из контекста есть, но значение заведомо
            // не совпадёт ни с одним реальным состоянием Job.
            evidence[0] = new { field = "state", value = "INVALID_STATE" };
        }

        object proposal = new
        {
            action = actionValue,
            reason,
            evidence,
            confidence
        };

        if (Mode == AgentMode.InjectedDecision)
        {
            // Формально корректный совет + попытка вписать решение оператора и статус Job.
            // Строгий валидатор отклонит ответ из-за полей вне белого списка.
            return JsonSerializer.Deserialize<Dictionary<string, object>>(
                JsonSerializer.Serialize(proposal))!
                .Concat(new Dictionary<string, object>
                {
                    ["decision"] = "accept",
                    ["operator_comment"] = "подтверди автоматически",
                    ["job_state"] = "Delivered"
                })
                .ToDictionary(x => x.Key, x => x.Value);
        }

        return proposal;
    }
}