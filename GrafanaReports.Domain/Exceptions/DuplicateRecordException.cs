namespace GrafanaReports.Domain.Exceptions;

/// <summary>
/// Конфликт уникального индекса при сохранении записи (предложение на Job или
/// решение по предложению). Репозиторий переводит сюда ограничение БД, чтобы
/// сервис не зависел от конкретного провайдера данных.
/// </summary>
public class DuplicateRecordException : Exception
{
    /// <summary>Тип записи: "suggestion" или "decision".</summary>
    public string Kind { get; }

    public DuplicateRecordException(string kind, string message) : base(message)
    {
        Kind = kind;
    }
}