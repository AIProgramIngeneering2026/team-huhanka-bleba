namespace GrafanaReports.Domain.Grafana;

/// <summary>
/// Настройки подключения к Grafana HTTP API.
/// Адрес, токен и таймауты подставляются из конфигурации, поэтому в тестах
/// зависимость можно направить на fake-сервис без учётных данных поставщика.
/// </summary>
public sealed class GrafanaClientOptions
{
    /// <summary>Базовый адрес Grafana, например http://localhost:3000.</summary>
    public string BaseUrl { get; set; } = "http://localhost:3000";

    /// <summary>Токен сервисного аккаунта (заголовок Authorization: Bearer ...). Может быть пустым.</summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Таймаут одной попытки запроса. По контракту (docs/tool-contract.md)
    /// «нет ответа за 30 с» — это Transient-сбой upstream_unavailable.
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Общий предел ожидания всей операции вместе со всеми повторами.
    /// Когда бюджет исчерпан, новые попытки не начинаются, а операция завершается ошибкой таймаута.
    /// </summary>
    public TimeSpan OperationTimeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Максимум попыток на операцию. Повторяются только Transient-сбоеи
    /// (5xx, 429, 408, таймаут, обрыв соединения); Permanent-отказы выполняются один раз.
    /// </summary>
    public int MaxAttempts { get; set; } = 3;
}
