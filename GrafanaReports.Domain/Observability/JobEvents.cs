using Microsoft.Extensions.Logging;

namespace GrafanaReports.Domain.Observability;

/// <summary>
/// Единственная точка записи структурированных событий Job и запросов.
/// Все события содержат идентификатор Job (для событий Job), имя операции,
/// correlation ID и исход (или код ошибки) — по ним события одной Job связываются
/// между запросом создания, фоновым выполнением и последующими запросами состояния.
///
/// Правила безопасности журнала:
///   - сюда нельзя передавать секреты (токены, пароли, ключи) и содержимое
///     пользовательских документов: в журнал идут только идентификаторы и коды ошибок;
///   - текст ошибки берётся из исключения/результата Tool и не должен содержать
///     тело запроса; данные запроса хешируются (Idempotency), а не логируются.
/// </summary>
public static class JobEvents
{
    /// <summary>Job создана запросом (API). Событие несёт correlation ID запроса создания.</summary>
    public static void JobCreated(
        this ILogger logger, Guid jobId, string? correlationId)
        => logger.LogInformation(
            "Job created: JobId={JobId}, CorrelationId={CorrelationId}",
            jobId, correlationId);

    /// <summary>Начало выполнения операции Job (фоновая служба/воркер).</summary>
    public static void JobExecutionStarted(
        this ILogger logger, Guid jobId, string? correlationId, string operationName)
        => logger.LogInformation(
            "Job execution started: JobId={JobId}, Operation={Operation}, CorrelationId={CorrelationId}",
            jobId, operationName, correlationId);

    /// <summary>Операция Job завершилась ошибкой (попытка №{Attempt}).</summary>
    public static void JobOperationFailed(
        this ILogger logger, Guid jobId, string? correlationId,
        string operationName, int attempt, string errorCode, string? errorText)
        => logger.LogWarning(
            "Job operation failed: JobId={JobId}, Operation={Operation}, Attempt={Attempt}, " +
            "ErrorCode={ErrorCode}, CorrelationId={CorrelationId}, Detail={ErrorText}",
            jobId, operationName, attempt, errorCode, correlationId, errorText);

    /// <summary>Успешное завершение операции Job.</summary>
    public static void JobOperationCompleted(
        this ILogger logger, Guid jobId, string? correlationId, string operationName, int attempt)
        => logger.LogInformation(
            "Job operation completed: JobId={JobId}, Operation={Operation}, Attempt={Attempt}, " +
            "CorrelationId={CorrelationId}",
            jobId, operationName, attempt, correlationId);

    /// <summary>Job в целом выполнена успешно (финальная операция).</summary>
    public static void JobExecutionCompleted(
        this ILogger logger, Guid jobId, string? correlationId)
        => logger.LogInformation(
            "Job execution completed: JobId={JobId}, CorrelationId={CorrelationId}",
            jobId, correlationId);

    /// <summary>Job переведена в Failed: исход с кодом ошибки.</summary>
    public static void JobFailed(
        this ILogger logger, Guid jobId, string? correlationId, string errorCode, string? errorText)
        => logger.LogError(
            "Job failed: JobId={JobId}, ErrorCode={ErrorCode}, CorrelationId={CorrelationId}, Detail={ErrorText}",
            jobId, errorCode, correlationId, errorText);

    /// <summary>Чтение состояния Job через API: correlation ID запроса и job_id связывают запись с Job.</summary>
    public static void JobStateRead(
        this ILogger logger, Guid jobId, string? correlationId)
        => logger.LogInformation(
            "Job state read: JobId={JobId}, CorrelationId={CorrelationId}",
            jobId, correlationId);

    /// <summary>Итог обработки HTTP-запроса: каждому запросу соответствует своя запись.</summary>
    public static void HttpRequestCompleted(
        this ILogger logger, string method, string path, int statusCode, string? correlationId)
        => logger.LogInformation(
            "HTTP request completed: Method={Method}, Path={Path}, StatusCode={StatusCode}, " +
            "CorrelationId={CorrelationId}",
            method, path, statusCode, correlationId);

    /// <summary>Анализ завершённой Job запрошен, предложение агента сохранено (практика 8).
    /// В журнал идут только идентификаторы; reason агента и данные Job не логируются.</summary>
    public static void SuggestionRequested(
        this ILogger logger, Guid jobId, Guid suggestionId, string action, string? correlationId)
        => logger.LogInformation(
            "Job suggestion saved: JobId={JobId}, SuggestionId={SuggestionId}, Action={Action}, " +
            "CorrelationId={CorrelationId}",
            jobId, suggestionId, action, correlationId);

    /// <summary>Отказ анализа/решения: код ошибки и причина (без секретов и содержимого документов).</summary>
    public static void SuggestionRejected(
        this ILogger logger, Guid jobId, string? correlationId, string errorCode, string reason)
        => logger.LogWarning(
            "Job suggestion rejected: JobId={JobId}, ErrorCode={ErrorCode}, Reason={Reason}, " +
            "CorrelationId={CorrelationId}",
            jobId, errorCode, reason, correlationId);

    /// <summary>Решение оператора по предложению записано (практика 8). Комментарий
    /// оператора — пользовательский текст, в журнал не выводится.</summary>
    public static void SuggestionDecisionSaved(
        this ILogger logger, Guid jobId, Guid suggestionId, string decision, string? correlationId)
        => logger.LogInformation(
            "Job suggestion decision saved: JobId={JobId}, SuggestionId={SuggestionId}, Decision={Decision}, " +
            "CorrelationId={CorrelationId}",
            jobId, suggestionId, decision, correlationId);
}