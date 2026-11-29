using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain;

/// <summary>
/// Интерфейс для хранилища Job. Реализация в памяти по умолчанию.
/// Ядро не зависит от БД — хранение через этот интерфейс.
/// </summary>
public interface IJobStorage
{
    /// <summary>
    /// Создать новый Job и сохранить его.
    /// </summary>
    Task CreateAsync(Job job, CancellationToken cancellationToken = default);

    /// <summary>
    /// Получить Job по Id. Возвращает null если не найден.
    /// </summary>
    Task<Job?> GetAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Обновить Job (сохранить новое состояние).
    /// </summary>
    Task UpdateAsync(Job job, CancellationToken cancellationToken = default);

    /// <summary>
    /// Получить список активных (не терминальных) Jobs.
    /// </summary>
    Task<IEnumerable<Job>> GetActiveJobsAsync(CancellationToken cancellationToken = default);
}
