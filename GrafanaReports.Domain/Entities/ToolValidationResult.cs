namespace GrafanaReports.Domain.Entities;

/// <summary>
/// Описание валидации параметров для Tool.
/// </summary>
public class ToolValidationResult
{
    public bool IsValid { get; }
    public string? ErrorField { get; }
    public string? ErrorMessage { get; }

    private ToolValidationResult(bool isValid, string? errorField = null, string? errorMessage = null)
    {
        IsValid = isValid;
        ErrorField = errorField;
        ErrorMessage = errorMessage;
    }

    public static ToolValidationResult Success() => new(true);

    public static ToolValidationResult Fail(string fieldName, string message) =>
        new(false, fieldName, message);
}