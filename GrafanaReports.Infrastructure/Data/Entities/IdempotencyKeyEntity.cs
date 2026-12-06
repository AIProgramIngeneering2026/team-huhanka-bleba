using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Infrastructure.Data.Entities;

public class IdempotencyKeyEntity
{
    public Guid Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public byte[] RequestBodyHash { get; set; } = [];
    public Guid? JobId { get; set; }
    public int StatusCode { get; set; }
    public DateTime CreatedAt { get; set; }

    public static IdempotencyKeyEntity FromDomain(IdempotencyKey domain)
    {
        return new IdempotencyKeyEntity
        {
            Id = domain.Id,
            Key = domain.Key,
            RequestBodyHash = domain.RequestBodyHash,
            JobId = domain.JobId,
            StatusCode = domain.StatusCode,
            CreatedAt = domain.CreatedAt
        };
    }

    public IdempotencyKey ToDomain()
    {
        return new IdempotencyKey
        {
            Id = Id,
            Key = Key,
            RequestBodyHash = RequestBodyHash,
            JobId = JobId,
            StatusCode = StatusCode,
            CreatedAt = CreatedAt
        };
    }
}
