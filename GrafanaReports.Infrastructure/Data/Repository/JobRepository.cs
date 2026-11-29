using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GrafanaReports.Infrastructure.Data.Repository;

/// <summary>
/// EF Core-based repository for Job entity persistence.
/// Handles mapping between domain objects and database entities.
/// </summary>
public class JobRepository : IJobRepository
{
    private readonly AppDbContext _context;

    public JobRepository(AppDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public async Task<Job> AddAsync(Job job, CancellationToken cancellationToken = default)
    {
        var entity = JobEntity.FromDomain(job);
        await _context.Jobs.AddAsync(entity, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        return job;
    }

    public async Task<Job?> GetByIdAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        var entity = await _context.Jobs.FindAsync([jobId], cancellationToken);
        return entity?.ToDomain();
    }

    public async Task UpdateAsync(Job job, CancellationToken cancellationToken = default)
    {
        var entity = JobEntity.FromDomain(job);
        _context.Entry(entity).State = EntityState.Modified;
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Атомарно обновляет Job и записывает историю выполнения в одной транзакции БД.
    /// </summary>
    public async Task UpdateJobWithHistoryAsync(
        Job job,
        IEnumerable<JobExecutionHistory> histories,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            // Обновляем Job
            var entity = JobEntity.FromDomain(job);
            _context.Entry(entity).State = EntityState.Modified;
            await _context.SaveChangesAsync(cancellationToken);

            // Записываем историю выполнения
            foreach (var history in histories)
            {
                var historyEntity = new JobExecutionHistoryEntity
                {
                    Id = history.Id,
                    JobId = history.JobId,
                    OperationName = history.OperationName,
                    Success = history.Success,
                    ResultDataJson = history.ResultDataJson,
                    ErrorText = history.ErrorText,
                    AttemptNumber = history.AttemptNumber
                };
                await _context.JobExecutionHistories.AddAsync(historyEntity, cancellationToken);
            }
            await _context.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<IEnumerable<Job>> GetActiveJobsAsync(CancellationToken cancellationToken = default)
    {
        var entities = await _context.Jobs
            .Where(j => j.State != State.Delivered
                     && j.State != State.PartiallyDelivered
                     && j.State != State.Failed
                     && j.State != State.Cancelled)
            .ToListAsync(cancellationToken);

        return entities.Select(e => e.ToDomain());
    }

    public async Task<IEnumerable<Job>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var entities = await _context.Jobs.ToListAsync(cancellationToken);
        return entities.Select(e => e.ToDomain());
    }
}
