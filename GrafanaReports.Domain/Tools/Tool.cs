using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain.Tools;

/// <summary>
/// Абстрактный базовый класс для Tool.
/// Каждый конкретный Tool реализует:
/// 1. Валидацию входных параметров (IsValidParameters)
/// 2. Выполнение операции (ExecuteCore)
/// 
/// Базовый метод Execute() вызывает валидацию, и если параметры неверны —
/// возвращает ошибку через ToolResult.Fail с кодом invalid_parameter.
/// </summary>
public abstract class Tool
{
    /// <summary>
    /// Имя операции (уникальный идентификатор для Registry).
    /// </summary>
    public abstract string OperationName { get; }

    /// <summary>
    /// Валидация входных параметров.
    /// Должен возвращать ValidationResult.Success(), если параметры корректны,
    /// или ValidationResult.Fail(fieldName, message) — если нет.
    /// </summary>
    protected abstract ToolValidationResult ValidateParameters(object? parameters);

    /// <summary>
    /// Основная логика выполнения Tool.
    /// Вызывается только после успешной валидации параметров.
    /// </summary>
    protected abstract Task<ToolResult> ExecuteCoreAsync(object? parameters, CancellationToken cancellationToken = default);

    /// <summary>
    /// Выполняет Tool: сначала валидирует параметры, затем выполняет операцию.
    /// При неверных параметрах возвращает ToolResult.Fail с ошибкой "Неверные параметры: поле '...'"
    /// </summary>
    public async Task<ToolResult> ExecuteAsync(object? parameters, CancellationToken cancellationToken = default)
    {
        var validation = ValidateParameters(parameters);
        if (!validation.IsValid)
        {
            throw new ArgumentException();
        }

        return await ExecuteCoreAsync(parameters, cancellationToken).ConfigureAwait(false);
    }
}
