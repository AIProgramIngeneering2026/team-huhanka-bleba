namespace GrafanaReports.Domain.Entities;

/// <summary>
/// Сущность для хранения ключей идемпотентности.
/// Позволяет возвращать предыдущий ответ при повторных запросах с тем же ключом и телом,
/// либо генерировать ошибку при несовпадении тела.
/// </summary>
public class IdempotencyKey
{
    public Guid Id { get; set; }

    /// <summary>
    /// Ключ идемпотентности из заголовка Idempotency-Key.
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// Хеш тела запроса для проверки совпадения.
    /// </summary>
    public byte[] RequestBodyHash { get; set; } = [];

    /// <summary>
    /// Идентификатор созданного Job (если операция прошла успешно).
    /// </summary>
    public Guid? JobId { get; set; }

    /// <summary>
    /// HTTP статус-код ответа.
    /// </summary>
    public int StatusCode { get; set; }

    /// <summary>
    /// Время создания записи.
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
