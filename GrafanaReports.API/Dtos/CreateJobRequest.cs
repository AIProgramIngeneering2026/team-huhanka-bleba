using System.ComponentModel.DataAnnotations;

namespace GrafanaReports.API.Dtos;

/// <summary>
/// Запрос на создание нового Job.
/// </summary>
public class CreateJobRequest
{
    /// <summary>
    /// Название отчёта, для которого запускается Job. Необязательное, до 200 символов.
    /// Входит в тело запроса, по которому проверяется Idempotency-Key.
    /// </summary>
    [StringLength(200)]
    public string? ReportName { get; set; }
}
