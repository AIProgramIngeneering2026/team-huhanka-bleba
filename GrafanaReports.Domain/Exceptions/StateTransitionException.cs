namespace GrafanaReports.Domain.Exceptions;

/// <summary>
/// Ошибка перехода состояния Job.
/// </summary>
public class StateTransitionException : Exception
{
    public string ErrorCode { get; }

    internal StateTransitionException(string errorCode, string message) : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>
    /// Ошибка «неверные параметры» с указанием поля.
    /// </summary>
    public static StateTransitionException InvalidParameter(string fieldName) =>
        new("invalid_parameter", $"Неверные параметры: поле '{fieldName}'");

    /// <summary>
    /// Ошибка «неизвестная операция».
    /// </summary>
    public static StateTransitionException UnknownOperation(string operationName) =>
        new("unknown_operation", $"Неизвестная операция: '{operationName}'");
}