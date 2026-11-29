using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Infrastructure.Data.Entities;

/// <summary>
/// EF Core entity для истории выполнения операций над Job.
/// </summary>
public class JobExecutionHistoryEntity
{
    public Guid Id { get; set; }

    /// <summary>
    /// Ссылка на Job.
    /// </summary>
    public Guid JobId { get; set; }

    /// <summary>
    /// Имя выполненной операции (OperationName).
    /// </summary>
    public string OperationName { get; set; } = string.Empty;

    /// <summary>
    /// Результат выполнения: true если успешно.
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Данные результата в JSON — только при success=true.
    /// </summary>
    public string? ResultDataJson { get; set; }

    /// <summary>
    /// Текст ошибки — только при success=false.
    /// </summary>
    public string? ErrorText { get; set; }

    /// <summary>
    /// Номер попытки (1-based).
    /// </summary>
    public int AttemptNumber { get; set; }

    public JobExecutionHistory ToDomain()
    {
        return new JobExecutionHistory(
            JobId,
            OperationName,
            Success,
            ResultDataJson != null ? System.Text.Json.JsonSerializer.Deserialize<ResultData>(ResultDataJson) : null,
            ErrorText,
            AttemptNumber);
    }

    /// <summary>
    /// Вспомогательный класс для десериализации ResultDataJson.
    /// </summary>
    private class ResultData { }
}
