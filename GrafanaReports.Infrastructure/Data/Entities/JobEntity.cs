using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;

namespace GrafanaReports.Infrastructure.Data.Entities;

public class JobEntity
{
    public Guid Id { get; set; }

    /// <summary>
    /// Идентификатор пользователя-владельца задания.
    /// </summary>
    public Guid OwnerId { get; set; }

    public State State { get; set; }

    public string? LastExecutedOperationName { get; set; }

    /// <summary>
    /// Correlation ID запроса, создавшего Job (см. Job.CreatedCorrelationId).
    /// </summary>
    public string? CreatedCorrelationId { get; set; }

    public State? LastStateBeforeRetry { get; set; }

    public JobStrategy Strategy { get; set; }

    public Job ToDomain()
    {
        var job = new Job
        {
            Id = Id,
            OwnerId = OwnerId,
            State = State,
            LastExecutedOperationName = LastExecutedOperationName,
            LastStateBeforeRetry = LastStateBeforeRetry,
            CreatedCorrelationId = CreatedCorrelationId,
            Strategy = Strategy
        };
        return job;
    }

    public static JobEntity FromDomain(Job domain)
    {
        return new JobEntity
        {
            Id = domain.Id,
            OwnerId = domain.OwnerId,
            State = domain.State,
            LastExecutedOperationName = domain.LastExecutedOperationName,
            LastStateBeforeRetry = domain.LastStateBeforeRetry,
            CreatedCorrelationId = domain.CreatedCorrelationId,
            Strategy = domain.Strategy
        };
    }
}
