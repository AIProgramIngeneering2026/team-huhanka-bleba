namespace GrafanaReports.Domain.Entities;

/// <summary>
/// Результат выполнения Tool.
/// </summary>
public class ToolResult
{
    public bool Success { get; }
    public object? Data { get; }
    public string? Error { get; }

    private ToolResult(bool success, object? data = null, string? error = null)
    {
        Success = success;
        Data = data;
        Error = error;
    }

    public static ToolResult Ok(object? data = null) => new(true, data);
    public static ToolResult Fail(string error) => new(false, error: error);
}