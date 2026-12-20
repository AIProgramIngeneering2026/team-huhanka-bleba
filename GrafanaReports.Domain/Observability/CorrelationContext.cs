namespace GrafanaReports.Domain.Observability;

/// <summary>
/// Фоновый (ambient) correlation ID текущего асинхронного потока.
/// Устанавливается middleware'ом API на время обработки запроса и читается
/// кодом, который не получает контекст через конструктор (контроллеры получают его
/// через <see cref="ICorrelationContext"/>). AsyncLocal гарантирует, что значения
/// разных запросов не смешиваются.
/// </summary>
public static class CurrentCorrelation
{
    private static readonly AsyncLocal<string?> _value = new();

    /// <summary>Correlation ID текущего запроса или null, если он не задан.</summary>
    public static string? Value
    {
        get => _value.Value;
        set => _value.Value = value;
    }
}

/// <summary>
/// Correlation ID текущего HTTP-запроса. Регистрируется в scope запроса:
/// middleware API подставляет сюда значение заголовка X-Correlation-ID
/// (или генерирует новое), а контроллеры и служба доставки используют его
/// для связных записей журнала.
/// </summary>
public interface ICorrelationContext
{
    /// <summary>Correlation ID текущего запроса; пустая строка, если не задан.</summary>
    string CorrelationId { get; }
}

/// <summary>
/// Реализация <see cref="ICorrelationContext"/> поверх ambient-значения.
/// Не хранит собственного состояния: читает то, что middleware установил на время запроса.
/// </summary>
public sealed class CorrelationContext : ICorrelationContext
{
    public string CorrelationId => CurrentCorrelation.Value ?? string.Empty;
}