namespace GrafanaReports.Domain.Grafana;

/// <summary>
/// Класс сбоя Grafana-адаптера. Вид сбоя задан контрактом (docs/tool-contract.md, раздел grafana.collect):
/// Transient — повтор может помочь (5xx, 429, таймаут, обрыв соединения),
/// Permanent — повтор бессмыслен (401/403, 404, нарушение контракта ответа).
/// </summary>
public enum GrafanaApiErrorKind
{
    /// <summary>Временный сбой: повтор в пределах лимита и общего времени допустим.</summary>
    Transient,

    /// <summary>Постоянный отказ: повторять нельзя.</summary>
    Permanent
}

/// <summary>
/// Ошибка обращения к Grafana HTTP API. Сообщение не содержит токенов (см. «Без секретов в ошибках»).
/// </summary>
public class GrafanaApiException : Exception
{
    /// <summary>Код отказа по контракту: upstream_unavailable, timeout, upstream_rejected,
    /// dashboard_not_found, upstream_bad_response.</summary>
    public string Code { get; }

    /// <summary>HTTP-статус ответа, если он был получен; иначе null (таймаут, обрыв соединения).</summary>
    public int? StatusCode { get; }

    public GrafanaApiErrorKind Kind { get; }

    public bool IsTransient => Kind == GrafanaApiErrorKind.Transient;

    public GrafanaApiException(string code, string message, GrafanaApiErrorKind kind, int? statusCode = null)
        : base(message)
    {
        Code = code;
        StatusCode = statusCode;
        Kind = kind;
    }
}
