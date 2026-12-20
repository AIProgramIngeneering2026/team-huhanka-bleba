using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Exceptions;

namespace GrafanaReports.Domain.Entities;

/// <summary>
/// Сущность Job — представляет собой задачу с жизненным циклом.
/// Содержит правила переходов между состояниями внутри себя.
/// Не зависит от фреймворков и БД.
/// </summary>
public class Job
{
    public Guid Id { get; internal set; }

    /// <summary>
    /// Идентификатор пользователя-владельца задания.
    /// </summary>
    public Guid OwnerId { get; set; }

    public State State { get; internal set; }

    public string? LastExecutedOperationName { get; set; }

    /// <summary>
    /// Correlation ID HTTP-запроса, создавшего Job.
    /// Заполняется при создании через API и попадает в журнал фонового выполнения,
    /// чтобы события одной Job можно было связать с запросом-создателем.
    /// </summary>
    public string? CreatedCorrelationId { get; set; }

    public State? LastStateBeforeRetry { get; set; }

    public JobStrategy Strategy { get; internal set; }

    // Допустимые переходы: из какого состояния в какое
    private static readonly HashSet<(State From, State To)> Transitions =
    [
        (State.Scheduled, State.Collecting),
        (State.Scheduled, State.Cancelled),

        // Collecting transitions
        (State.Collecting, State.Aggregating),
        (State.Collecting, State.Retrying),
        (State.Collecting, State.Failed),
        (State.Collecting, State.Cancelled),

        // Aggregating transitions
        (State.Aggregating, State.Narrating),
        (State.Aggregating, State.Rendering),
        (State.Aggregating, State.Retrying),
        (State.Aggregating, State.Failed),
        (State.Aggregating, State.Cancelled),

        // Narrating transitions
        (State.Narrating, State.Rendering),
        (State.Narrating, State.Retrying),
        (State.Narrating, State.Failed),
        (State.Narrating, State.Cancelled),

        // Rendering transitions
        (State.Rendering, State.AwaitingApproval),
        (State.Rendering, State.Delivering),
        (State.Rendering, State.Retrying),
        (State.Rendering, State.Failed),
        (State.Rendering, State.Cancelled),

        // AwaitingApproval transitions
        (State.AwaitingApproval, State.Delivering),
        (State.AwaitingApproval, State.Cancelled),

        // Delivering transitions
        (State.Delivering, State.Delivered),
        (State.Delivering, State.PartiallyDelivered),
        (State.Delivering, State.Retrying),
        (State.Delivering, State.Failed),
        (State.Delivering, State.Cancelled),

        // Retrying transitions
        (State.Retrying, State.Aggregating),
        (State.Retrying, State.Narrating),
        (State.Retrying, State.Rendering),
        (State.Retrying, State.AwaitingApproval),
        (State.Retrying, State.Delivering),
        (State.Retrying, State.PartiallyDelivered),
        (State.Retrying, State.Delivered),
        (State.Retrying, State.Failed),
        (State.Retrying, State.Cancelled)

        // Terminal states have no outgoing transitions
    ];

    /// <summary>
    /// Терминальные состояния — из них нет исходящих переходов.
    /// </summary>
    private static readonly HashSet<State> TerminalStates =
    [
        State.Delivered,
        State.PartiallyDelivered,
        State.Failed,
        State.Cancelled
    ];

    /// <summary>
    /// Зацикленные состояния — из них есть переходы в себя.
    /// </summary>
    private static readonly HashSet<State> CycledStates = TerminalStates.Concat([State.Retrying]).ToHashSet();

    public Job()
    {
        Id = Guid.NewGuid();
        OwnerId = Guid.Empty; // Will be set by controller
        State = State.Scheduled;
    }

    /// <summary>
    /// Проверяет, имеет ли пользователь доступ к этому заданию.
    /// Доступ имеют: владелец задания и администраторы.
    /// </summary>
    public bool HasAccess(Guid userId, Role userRole)
    {
        return OwnerId == userId || userRole == Role.Administrator;
    }

    /// <summary>
    /// Выполняет переход состояния по событию.
    /// Бросает StateTransitionException если переход недопустим.
    /// </summary>
    public void Transition(State state)
    {
        if (TerminalStates.Contains(State) && state != State)
        {
            throw new StateTransitionException(
                "terminal_state",
                $"Job в терминальном состоянии '{State}', переход '{state}' не разрешен");
        }

        var key = (State, state);
        if (!Transitions.Contains(key) && (State != state || !CycledStates.Contains(state)))
        {
            throw new StateTransitionException(
                "invalid_transition",
                $"Недопустимый переход: из '{State}' в '{state}'. Разрешенные состояния: [{string.Join(", ", GetAllowedNextStates())}]");
        }

        if (LastStateBeforeRetry != null && !Transitions.Contains((LastStateBeforeRetry.Value, state)))
        {
            throw new StateTransitionException(
                "invalid_transition",
                $"Недопустимый переход: из повторного '{LastStateBeforeRetry}' в '{state}'. Разрешенные состояния: [{string.Join(", ", GetAllowedNextStates())}]");
        }

        if (state == State.Retrying && State != State.Retrying) LastStateBeforeRetry = State;
        if (State == State.Retrying && state != State.Retrying) LastStateBeforeRetry = null;
        State = state;
    }

    /// <summary>
    /// Возвращает список разрешенных событий для текущего состояния.
    /// </summary>
    public List<State> GetAllowedNextStates() => Transitions
        .Where(k => k.From == (LastStateBeforeRetry ?? State))
        .Select(k => k.To)
        .ToList();

    /// <summary>
    /// Является ли Job в рабочем состоянии (не терминальное и не Scheduled).
    /// </summary>
    public bool IsWorking() => !TerminalStates.Contains(State) && State != State.Scheduled;

    /// <summary>
    /// Является ли Job завершенным.
    /// </summary>
    public bool IsCompleted() => State is State.Delivered or State.PartiallyDelivered;

    /// <summary>
    /// Является ли Job завершенным (включая Failed и Cancelled).
    /// </summary>
    public bool IsTerminated() => TerminalStates.Contains(State);

    public void UpdateStrategy(JobStrategy strategy)
    {
        if (strategy.Stages.Length == 0)
            throw new ArgumentException();

        if (strategy.Stages.Zip(strategy.Stages.Skip(1))
            .Select(x => (x.First.ExecutingState, x.Second.ExecutingState))
            .Any(x => !Transitions.Contains(x)))
            throw new ArgumentException();

        if (!TerminalStates.Contains(strategy.Stages.Last().ExecutingState))
            throw new ArgumentException();

        Strategy = strategy;
    }
}