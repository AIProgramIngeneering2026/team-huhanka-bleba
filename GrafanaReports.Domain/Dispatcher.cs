using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Exceptions;
using GrafanaReports.Domain.Tools;

namespace GrafanaReports.Domain;

/// <summary>
/// Диспетчер — оркестратор жизненного цикла Job.
/// 
/// Берет Tool из Registry, запускает его, и по результату/исключению
/// переводит Job в новое состояние.
/// Конкретных Tool не знает: новый Tool добавляется без правки Dispatcher.
/// </summary>
public class Dispatcher
{
    private int RetriesPerToolCount { get; }

    private readonly Registry _registry;
    private readonly IJobStorage _storage;

    public Dispatcher(Registry registry, IJobStorage storage)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        RetriesPerToolCount = 3;
    }

    /// <summary>
    /// Выполняет операцию для Job:
    /// 1. Берет Tool из Registry по имени операции
    /// 2. Запускает Tool с параметрами Job
    /// 3. По результату (успех/ошибка) переводит Job в новое состояние
    /// 
    /// Ошибки валидации параметров (invalid_parameter) и неизвестной операции (unknown_operation)
    /// бросаются как StateTransitionException.
    /// </summary>
    public async Task<object?> ExecuteOperationAsync(
        Job job,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        if (job.IsTerminated())
        {
            throw new StateTransitionException(
                "terminal_state",
                $"Job в терминальном состоянии '{job.State}'");
        }

        if (job.Strategy.Stages.Length == 0)
        {
            job.Transition(State.Failed);
            await _storage.UpdateAsync(job, cancellationToken);
            return null;
        }

        var operation = job.LastExecutedOperationName != null
            ? job.Strategy.GetStageAfterOperationName(job.LastExecutedOperationName)
            : job.Strategy.Stages.Skip(1).First();

        if (job.LastExecutedOperationName == null)
        {
            job.Transition(operation.ExecutingState);
            await _storage.UpdateAsync(job, cancellationToken);
        }

        var tool = _registry.GetTool(operation.ExecutingOperationName);

        ToolResult result = null!;
        for (var i = 0; i < (tool is IRetryableTool ? RetriesPerToolCount : 1); i++)
        {
            try
            {
                result = await tool.ExecuteAsync(parameters, cancellationToken);
            }
            catch (ArgumentException)
            {
                break;
            }
            catch (Exception ex) when (ex is not StateTransitionException)
            {
                job.Transition(GetFailureNextState(tool));
                await _storage.UpdateAsync(job, cancellationToken);
                continue;
            }

            if (result == null!)
            {
                throw new AggregateException();
            }

            if (result is { Success: false })
            {
                job.Transition(GetFailureNextState(tool));
                await _storage.UpdateAsync(job, cancellationToken);
                continue;
            }

            break;
        }

        if (result is not { Success: true })
        {
            job.Transition(State.Failed);
            await _storage.UpdateAsync(job, cancellationToken);
            return null;
        }

        var nextOperation = job.Strategy.GetStageAfterOperationName(operation.ExecutingOperationName);
        job.Transition(nextOperation.ExecutingState);
        job.LastExecutedOperationName = operation.ExecutingOperationName;
        await _storage.UpdateAsync(job, cancellationToken);
        return result.Data;
    }

    private State GetFailureNextState(Tool tool) => tool is IRetryableTool ? State.Retrying : State.Failed;
}
