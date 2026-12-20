namespace GrafanaReports.Domain.Entities;

/// <summary>
/// Результат выполнения Tool.
/// </summary>
public class ToolResult
{
    public bool Success { get; }
    public object? Data { get; }
    public string? Error { get; }

    /// <summary>Машинный код отказа по контракту Tool (например, upstream_unavailable); null, если Tool его не задал.</summary>
    public string? ErrorCode { get; }

    private ToolResult(bool success, object? data = null, string? error = null, string? errorCode = null)
    {
        Success = success;
        Data = data;
        Error = error;
        ErrorCode = errorCode;
    }

    public static ToolResult Ok(object? data = null) => new(true, data);
    public static ToolResult Fail(string error, string? errorCode = null) => new(false, error: error, errorCode: errorCode);
}