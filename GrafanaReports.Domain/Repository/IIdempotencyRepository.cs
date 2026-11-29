using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain.Repository;

/// <summary>
/// Репозиторий для хранения и обработки ключей идемпотентности.
/// </summary>
public interface IIdempotencyRepository
{
    /// <summary>
    /// Найти запись по ключу идемпотентности.
    /// </summary>
    Task<IdempotencyKey?> FindByKeyAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Сохранить новую запись ключа идемпотентности.
    /// </summary>
    Task CreateAsync(IdempotencyKey idempotencyKey, CancellationToken cancellationToken = default);
}
