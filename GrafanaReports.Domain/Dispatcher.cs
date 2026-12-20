using GrafanaReports.Domain.Observability;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Exceptions;
using GrafanaReports.Domain.Grafana;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Domain.Tools;
using Microsoft.Extensions.Logging;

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
    private readonly IJobRepository _repository;
    private readonly ILogger<Dispatcher> _logger;

    public Dispatcher(Registry registry, IJobRepository repository, ILogger<Dispatcher> logger)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        RetriesPerToolCount = 3;
    }

    /// <summary>
    /// Выполняет операцию для Job:
    /// 1. Берет Tool из Registry по имени операции
    /// 2. Запускает Tool с параметрами Job
    /// 3. По результату (успех/ошибка) переводит Job в новое состояние
    /// 
    /// Состояние Job и история выполнения записываются атомарно — в одной транзакции БД.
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

        var executionHistories = new List<JobExecutionHistory>();

        if (job.Strategy.Stages.Length == 0)
        {
            job.Transition(State.Failed);
            await _repository.UpdateJobWithHistoryAsync(job, executionHistories, cancellationToken);
            return null;
        }

        var operation = job.LastExecutedOperationName != null
            ? job.Strategy.GetStageAfterOperationName(job.LastExecutedOperationName)
            : job.Strategy.Stages.Skip(1).First();

        if (job.LastExecutedOperationName == null)
        {
            job.Transition(operation.ExecutingState);
            await _repository.UpdateJobWithHistoryAsync(job, executionHistories, cancellationToken);
        }

        // Correlation ID фонового выполнения: ID запроса, создавшего Job (хранится в Job),
        // а если его нет — ambient ID текущего контекста (например, ручной запуск).
        var correlationId = job.CreatedCorrelationId ?? CurrentCorrelation.Value;

        _logger.JobExecutionStarted(job.Id, correlationId, operation.ExecutingOperationName);

        var tool = _registry.GetTool(operation.ExecutingOperationName);

        ToolResult result = null!;
        // Причина последней неудачной попытки: с ней Job уходит в Failed, она же попадает в итоговое событие.
        var lastErrorCode = "job_failed";
        string? lastErrorText = null;
        for (var i = 0; i < (tool is IRetryableTool ? RetriesPerToolCount : 1); i++)
        {
            try
            {
                result = await tool.ExecuteAsync(parameters, cancellationToken);
            }
            catch (ArgumentException)
            {
                lastErrorCode = "invalid_parameters";
                lastErrorText = "неверные параметры операции";
                break;
            }
            // Отмена нашим токеном — это остановка воркера, а не сбой Tool: не повторяем и не переводим Job в Failed,
            // исключение уходит наверх, Job остаётся в рабочем состоянии и продолжится после перезапуска.
            // OperationCanceledException без отмены токена (таймаут HttpClient) — обычный сбой Tool, его повторяем.
            catch (Exception ex) when (ex is not StateTransitionException
                                       && !(ex is OperationCanceledException
                                            && cancellationToken.IsCancellationRequested))
            {
                lastErrorCode = ex is GrafanaApiException grafana ? grafana.Code : "tool_exception";
                lastErrorText = ex.Message;
                _logger.JobOperationFailed(
                    job.Id, correlationId, operation.ExecutingOperationName, i + 1,
                    lastErrorCode, lastErrorText);
                executionHistories.Add(new JobExecutionHistory(
                    job.Id,
                    operation.ExecutingOperationName,
                    false,
                    errorText: ex.Message,
                    attemptNumber: i + 1));

                job.Transition(GetFailureNextState(tool));
                await _repository.UpdateJobWithHistoryAsync(job, executionHistories, cancellationToken);
                continue;
            }

            if (result == null)
            {
                throw new AggregateException();
            }

            if (result is { Success: false })
            {
                lastErrorCode = result.ErrorCode ?? "tool_failure";
                lastErrorText = result.Error;
                _logger.JobOperationFailed(
                    job.Id, correlationId, operation.ExecutingOperationName, i + 1,
                    lastErrorCode, lastErrorText);
                executionHistories.Add(new JobExecutionHistory(
                    job.Id,
                    operation.ExecutingOperationName,
                    result.Success,
                    result.Data,
                    errorText: result.Error,
                    attemptNumber: i + 1));

                job.Transition(GetFailureNextState(tool));
                await _repository.UpdateJobWithHistoryAsync(job, executionHistories, cancellationToken);
                continue;
            }

            _logger.JobOperationCompleted(
                job.Id, correlationId, operation.ExecutingOperationName, i + 1);
            executionHistories.Add(new JobExecutionHistory(
                job.Id,
                operation.ExecutingOperationName,
                result.Success,
                result.Data,
                attemptNumber: i + 1));

            break;
        }

        if (result is not { Success: true })
        {
            _logger.JobFailed(
                job.Id, correlationId, lastErrorCode,
                lastErrorText ?? "операция не выполнена после всех попыток");
            job.Transition(State.Failed);
            await _repository.UpdateJobWithHistoryAsync(job, executionHistories, cancellationToken);
            return null;
        }

        var nextOperation = job.Strategy.GetStageAfterOperationName(operation.ExecutingOperationName);
        job.Transition(nextOperation.ExecutingState);
        job.LastExecutedOperationName = operation.ExecutingOperationName;
        await _repository.UpdateJobWithHistoryAsync(job, executionHistories, cancellationToken);

        if (nextOperation.ExecutingState == State.Delivered)
            _logger.JobExecutionCompleted(job.Id, correlationId);

        return result.Data;
    }

    private State GetFailureNextState(Tool tool) => tool is IRetryableTool ? State.Retrying : State.Failed;
}
