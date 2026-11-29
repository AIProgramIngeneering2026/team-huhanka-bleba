using GrafanaReports.Domain.Enums;

namespace GrafanaReports.Domain;

/// <summary>
/// Маркер интерфейса для Tool, который объявляет свои переходы состояний.
/// Если Tool не реализует этот интерфейс, Dispatcher использует
/// стандартные имена операций для вывода события (например "Collecting" -> CollectCompleted).
/// </summary>
public interface IToolWithTransitions
{
    /// <summary>
    /// Состояния перехода при успешном выполнении.
    /// </summary>
    (State From, State To) SuccessTransition { get; }

    /// <summary>
    /// Состояния перехода при ошибке выполнения (не валидации параметров).
    /// </summary>
    (State From, State To) FailureTransition { get; }
}