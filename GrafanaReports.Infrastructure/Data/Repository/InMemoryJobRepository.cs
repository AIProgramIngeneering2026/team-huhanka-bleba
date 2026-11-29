using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Repository;

namespace GrafanaReports.Infrastructure.Data.Repository;

/// <summary>
/// In-memory реализация IJobRepository.
/// Не зависит от фреймворков и БД. Используется по умолчанию.
/// </summary>
public class InMemoryJobRepository : IJobRepository
{
    private readonly Dictionary<Guid, Job> _jobs = new();
    private readonly List<JobExecutionHistory> _histories = new();
    private readonly object _lock = new();

    public async Task<Job> AddAsync(Job job, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            _jobs[job.Id] = job;
        }
        await Task.CompletedTask.ConfigureAwait(false);
        return job;
    }

    public async Task<Job?> GetByIdAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return _jobs.GetValueOrDefault(jobId);
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public async Task UpdateAsync(Job job, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (!_jobs.ContainsKey(job.Id))
                throw new KeyNotFoundException($"Job {job.Id} not found");

            _jobs[job.Id] = job;
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    /// Получить все Job (без фильтрации по статусу).
    /// </summary>
    public async Task<IEnumerable<Job>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return _jobs.Values.ToList();
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public async Task UpdateJobWithHistoryAsync(
        Job job,
        IEnumerable<JobExecutionHistory> histories,
        CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (!_jobs.ContainsKey(job.Id))
                throw new KeyNotFoundException($"Job {job.Id} not found");

            _jobs[job.Id] = job;
            foreach (var history in histories)
            {
                _histories.Add(history);
            }
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public async Task<IEnumerable<Job>> GetActiveJobsAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return _jobs.Values.Where(j => !j.IsTerminated()).ToList();
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }
}
