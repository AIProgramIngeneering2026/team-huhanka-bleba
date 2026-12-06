using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Exceptions;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Полная таблица переходов Job: каждая пара (из, в) проверяется отдельным случаем.
/// Ожидаемая таблица записана здесь вручную по docs/architecture.md, а не взята из кода Job:
/// если кто-то поменяет переходы в Job, тест покажет, какая именно пара разошлась со схемой.
/// </summary>
public class JobTransitionTableTests
{
    /// <summary>
    /// Разрешённые переходы по схеме состояний. Retrying здесь только как цель:
    /// куда можно уйти из Retrying, зависит от состояния до повтора (см. отдельные тесты ниже).
    /// </summary>
    private static readonly Dictionary<State, State[]> Allowed = new()
    {
        [State.Scheduled] = [State.Collecting, State.Cancelled],
        [State.Collecting] = [State.Aggregating, State.Retrying, State.Failed, State.Cancelled],
        [State.Aggregating] = [State.Narrating, State.Rendering, State.Retrying, State.Failed, State.Cancelled],
        [State.Narrating] = [State.Rendering, State.Retrying, State.Failed, State.Cancelled],
        [State.Rendering] = [State.AwaitingApproval, State.Delivering, State.Retrying, State.Failed, State.Cancelled],
        [State.AwaitingApproval] = [State.Delivering, State.Cancelled],
        [State.Delivering] = [State.Delivered, State.PartiallyDelivered, State.Retrying, State.Failed, State.Cancelled],
        // Терминальные: переход «в себя» разрешён и ничего не меняет, любой другой — ошибка terminal_state.
        [State.Delivered] = [State.Delivered],
        [State.PartiallyDelivered] = [State.PartiallyDelivered],
        [State.Failed] = [State.Failed],
        [State.Cancelled] = [State.Cancelled]
    };

    private static readonly HashSet<State> Terminal =
        [State.Delivered, State.PartiallyDelivered, State.Failed, State.Cancelled];

    /// <summary>
    /// Как довести новый Job до нужного состояния только разрешёнными переходами.
    /// </summary>
    private static readonly Dictionary<State, State[]> PathFromScheduled = new()
    {
        [State.Scheduled] = [],
        [State.Collecting] = [State.Collecting],
        [State.Aggregating] = [State.Collecting, State.Aggregating],
        [State.Narrating] = [State.Collecting, State.Aggregating, State.Narrating],
        [State.Rendering] = [State.Collecting, State.Aggregating, State.Rendering],
        [State.AwaitingApproval] = [State.Collecting, State.Aggregating, State.Rendering, State.AwaitingApproval],
        [State.Delivering] = [State.Collecting, State.Aggregating, State.Rendering, State.Delivering],
        [State.Delivered] = [State.Collecting, State.Aggregating, State.Rendering, State.Delivering, State.Delivered],
        [State.PartiallyDelivered] =
            [State.Collecting, State.Aggregating, State.Rendering, State.Delivering, State.PartiallyDelivered],
        [State.Failed] = [State.Collecting, State.Failed],
        [State.Cancelled] = [State.Cancelled]
    };

    public static TheoryData<State, State> AllowedPairs()
    {
        var data = new TheoryData<State, State>();
        foreach (var (from, targets) in Allowed)
        foreach (var to in targets)
            data.Add(from, to);
        return data;
    }

    public static TheoryData<State, State, string> ForbiddenPairs()
    {
        var data = new TheoryData<State, State, string>();
        foreach (var (from, targets) in Allowed)
        foreach (var to in Enum.GetValues<State>().Except(targets))
            data.Add(from, to, Terminal.Contains(from) ? "terminal_state" : "invalid_transition");
        return data;
    }

    [Theory]
    [MemberData(nameof(AllowedPairs))]
    public void Transition_AllowedPair_ChangesState(State from, State to)
    {
        // Arrange
        var job = CreateJobIn(from);

        // Act
        job.Transition(to);

        // Assert
        Assert.Equal(to, job.State);
    }

    [Theory]
    [MemberData(nameof(ForbiddenPairs))]
    public void Transition_ForbiddenPair_ThrowsWithErrorCodeAndKeepsState(State from, State to, string expectedCode)
    {
        // Arrange
        var job = CreateJobIn(from);

        // Act
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(to));

        // Assert
        Assert.Equal(expectedCode, ex.ErrorCode);
        Assert.Equal(from, job.State);
    }

    [Theory]
    [InlineData(State.Collecting, State.Aggregating)]
    [InlineData(State.Aggregating, State.Narrating)]
    [InlineData(State.Rendering, State.Delivering)]
    [InlineData(State.Delivering, State.Delivered)]
    [InlineData(State.Delivering, State.PartiallyDelivered)]
    [InlineData(State.Collecting, State.Failed)]
    [InlineData(State.Rendering, State.Cancelled)]
    [InlineData(State.Collecting, State.Retrying)]
    public void Transition_FromRetryingToTargetOfStateBeforeRetry_ChangesState(State beforeRetry, State to)
    {
        // Arrange
        var job = CreateJobIn(beforeRetry);
        job.Transition(State.Retrying);

        // Act
        job.Transition(to);

        // Assert
        Assert.Equal(to, job.State);
    }

    [Theory]
    [InlineData(State.Collecting, State.Narrating)]
    [InlineData(State.Collecting, State.Delivered)]
    [InlineData(State.Aggregating, State.Delivering)]
    [InlineData(State.Rendering, State.Delivered)]
    [InlineData(State.Delivering, State.AwaitingApproval)]
    public void Transition_FromRetryingToTargetNotAllowedBeforeRetry_ThrowsInvalidTransition(State beforeRetry, State to)
    {
        // Arrange
        var job = CreateJobIn(beforeRetry);
        job.Transition(State.Retrying);

        // Act
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(to));

        // Assert
        Assert.Equal("invalid_transition", ex.ErrorCode);
        Assert.Equal(State.Retrying, job.State);
    }

    [Fact]
    public void Transition_LeaveRetrying_ForgetsStateBeforeRetry()
    {
        // Arrange
        var job = CreateJobIn(State.Collecting);
        job.Transition(State.Retrying);

        // Act
        job.Transition(State.Aggregating);

        // Assert
        Assert.Null(job.LastStateBeforeRetry);
        Assert.Equal(Allowed[State.Aggregating].Order(), job.GetAllowedNextStates().Order());
    }

    [Fact]
    public void AllowedTable_CoversEveryStateExceptRetrying()
    {
        // Защита самого теста: новое состояние в enum без строки в таблице — тест должен упасть.
        var expected = Enum.GetValues<State>().Where(s => s != State.Retrying).Order();

        Assert.Equal(expected, Allowed.Keys.Order());
        Assert.Equal(expected, PathFromScheduled.Keys.Order());
    }

    private static Job CreateJobIn(State state)
    {
        var job = new Job();
        foreach (var step in PathFromScheduled[state])
            job.Transition(step);
        return job;
    }
}
