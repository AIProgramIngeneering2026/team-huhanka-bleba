namespace GrafanaReports.Domain.Enums;

public enum State
{
    Scheduled,
    Collecting,
    Aggregating,
    Narrating,
    Rendering,
    AwaitingApproval,
    Delivering,
    Delivered,
    PartiallyDelivered,
    Retrying,
    Failed,
    Cancelled
}
