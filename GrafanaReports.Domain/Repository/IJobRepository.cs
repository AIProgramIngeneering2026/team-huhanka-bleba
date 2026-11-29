using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain.Repository;

/// <summary>
/// Интерфейс для репозитория Job. Реализация в памяти по умолчанию.
/// Ядро не зависит от БД — хранение через этот интерфейс.
/// </summary>
public interface IJobRepository
{
    /// <summary>
    /// Создать новый Job и сохранить его.
    /// </summary>
    Task<Job> AddAsync(Job job, CancellationToken cancellationToken = default);

    /// <summary>
    /// Получить Job по Id. Возвращает null если не найден.
    /// </summary>
    Task<Job?> GetByIdAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Обновить Job (сохранить новое состояние).
    /// </summary>
    Task UpdateAsync(Job job, CancellationToken cancellationToken = default);

    /// <summary>
    /// Атомарно обновить Job и записать историю выполнения.
    /// Обе операции выполняются в одной транзакции — применяются обе или ни одна.
    /// </summary>
    Task UpdateJobWithHistoryAsync(
        Job job,
        IEnumerable<JobExecutionHistory> histories,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Получить список активных (не терминальных) Jobs.
    /// </summary>
    Task<IEnumerable<Job>> GetActiveJobsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Получить все Job без фильтрации по статусу.
    /// </summary>
    Task<IEnumerable<Job>> GetAllAsync(CancellationToken cancellationToken = default);
}
