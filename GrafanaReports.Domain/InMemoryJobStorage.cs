using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain;

/// <summary>
/// In-memory реализация IJobStorage.
/// Не зависит от фреймворков и БД.
/// </summary>
public class InMemoryJobStorage : IJobStorage
{
    private readonly Dictionary<Guid, Job> _jobs = new();
    private readonly object _lock = new();

    public async Task CreateAsync(Job job, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            _jobs[job.Id] = job;
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public async Task<Job?> GetAsync(Guid jobId, CancellationToken cancellationToken = default)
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

    public async Task<IEnumerable<Job>> GetActiveJobsAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return _jobs.Values.Where(j => !j.IsTerminated()).ToList();
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }
}