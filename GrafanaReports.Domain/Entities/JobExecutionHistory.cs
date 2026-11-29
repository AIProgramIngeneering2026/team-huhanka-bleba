namespace GrafanaReports.Domain.Entities;

/// <summary>
/// История выполнения операций над Job — результат каждого Tool.
/// </summary>
public class JobExecutionHistory
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>
    /// Ссылка на Job.
    /// </summary>
    public Guid JobId { get; init; }

    /// <summary>
    /// Имя выполненной операции (OperationName).
    /// </summary>
    public string OperationName { get; init; } = string.Empty;

    /// <summary>
    /// Результат выполнения: true если успешно.
    /// </summary>
    public bool Success { get; init; }

    /// <summary>
    /// Данные результата (JSON-serializable объект) — только при success=true.
    /// </summary>
    public string? ResultDataJson { get; init; }

    /// <summary>
    /// Текст ошибки — только при success=false.
    /// </summary>
    public string? ErrorText { get; init; }

    /// <summary>
    /// Номер попытки (1-based) — сколько раз Tool был вызван для этой операции.
    /// </summary>
    public int AttemptNumber { get; init; }

    private JobExecutionHistory() { /* EF Core */ }

    public JobExecutionHistory(
        Guid jobId,
        string operationName,
        bool success,
        object? resultData = null,
        string? errorText = null,
        int attemptNumber = 1)
    {
        JobId = jobId;
        OperationName = operationName;
        Success = success;
        ResultDataJson = resultData != null ? System.Text.Json.JsonSerializer.Serialize(resultData) : null;
        ErrorText = errorText;
        AttemptNumber = attemptNumber;
    }
}
