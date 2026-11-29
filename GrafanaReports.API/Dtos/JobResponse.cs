using GrafanaReports.Domain.Enums;

namespace GrafanaReports.API.Dtos;

/// <summary>
/// Ответ с информацией о Job.
/// </summary>
public class JobResponse
{
    /// <summary>
    /// Уникальный идентификатор Job.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Текущее состояние Job.
    /// </summary>
    public State State { get; set; }
}
