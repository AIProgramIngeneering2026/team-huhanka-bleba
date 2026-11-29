using GrafanaReports.Domain.Exceptions;
using GrafanaReports.Domain.Tools;

namespace GrafanaReports.Domain;

/// <summary>
/// Реестр операций — по имени операции выдает Tool.
/// Неизвестная операция бросает StateTransitionException с кодом "unknown_operation".
/// </summary>
public class Registry
{
    private readonly Dictionary<string, Tool> _tools = new();

    /// <summary>
    /// Регистрирует Tool для указанной операции.
    /// Если операция уже зарегистрирована — перезаписывает.
    /// </summary>
    public void Register(Tool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);

        _tools[tool.OperationName] = tool;
    }

    /// <summary>
    /// Получает Tool по имени операции.
    /// Бросает StateTransitionException с кодом "unknown_operation" если операция не найдена.
    /// </summary>
    public Tool GetTool(string operationName)
    {
        if (_tools.TryGetValue(operationName, out var tool))
            return tool;

        throw new StateTransitionException(
            "unknown_operation",
            $"Неизвестная операция: '{operationName}'");
    }

    /// <summary>
    /// Проверка существования операции без бросания исключения.
    /// </summary>
    public bool HasTool(string operationName) => _tools.ContainsKey(operationName);
}
