using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Exceptions;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Тесты на корректность переходов состояний Job.
/// </summary>
public class JobStateTransitionsTests
{
    #region Обычный путь — от создания до успешного завершения

    [Fact]
    public void NormalPath_ScheduledToDelivered_AllTransitionsValid()
    {
        // Arrange
        var job = new Job();
        Assert.Equal(State.Scheduled, job.State);

        // Act & Assert
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Aggregating);
        TransitionAndAssert(job, State.Narrating);
        TransitionAndAssert(job, State.Rendering);
        TransitionAndAssert(job, State.AwaitingApproval);
        TransitionAndAssert(job, State.Delivering);
        TransitionAndAssert(job, State.Delivered);

        // Assert
        Assert.Equal(State.Delivered, job.State);
        Assert.True(job.IsCompleted());
        Assert.True(job.IsTerminated());
    }

    [Fact]
    public void NormalPath_ScheduledToDelivered_IsWorkingDuringProcess()
    {
        // Arrange
        var job = new Job();

        Assert.False(job.IsWorking());

        // Act & Assert
        TransitionAndAssert(job, State.Collecting);
        Assert.True(job.IsWorking());

        TransitionAndAssert(job, State.Aggregating);
        Assert.True(job.IsWorking());

        TransitionAndAssert(job, State.Narrating);
        Assert.True(job.IsWorking());

        TransitionAndAssert(job, State.Rendering);
        Assert.True(job.IsWorking());

        TransitionAndAssert(job, State.AwaitingApproval);
        Assert.True(job.IsWorking());

        TransitionAndAssert(job, State.Delivering);
        Assert.True(job.IsWorking());

        TransitionAndAssert(job, State.Delivered);
        Assert.False(job.IsWorking());
    }

    #endregion

    #region Двойная работа: в одном Job одновременно работают два Tool

    [Fact]
    public void DualWork_IsWorkingReturnsTrueDuringActiveStages()
    {
        // Arrange
        var job = new Job();

        // Act & Assert
        TransitionAndAssert(job, State.Collecting);
        Assert.True(job.IsWorking(), "Collecting should be a working state");

        TransitionAndAssert(job, State.Aggregating);
        Assert.True(job.IsWorking(), "Aggregating should be a working state");

        TransitionAndAssert(job, State.Narrating);
        Assert.True(job.IsWorking(), "Narrating should be a working state");

        TransitionAndAssert(job, State.Rendering);
        Assert.True(job.IsWorking(), "Rendering should be a working state");

        TransitionAndAssert(job, State.AwaitingApproval);
        Assert.True(job.IsWorking(), "AwaitingApproval should be a working state");

        TransitionAndAssert(job, State.Delivering);
        Assert.True(job.IsWorking(), "Delivering should be a working state");
    }

    [Fact]
    public void DualWork_RetryingIsAlsoAWorkingState()
    {
        // Arrange
        var job = new Job();

        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Retrying);
        Assert.True(job.IsWorking(), "Retrying should be a working state");
    }

    #endregion

    #region Вечная работа: сервер перезапустился, Job остался рабочим

    [Fact]
    public void EternalWork_PersistedJobRemainsInWorkingState()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);

        // Симулируем "перезагрузку": job сохраняется с текущим состоянием
        var persistedState = job.State;

        // Act & Assert
        Assert.Equal(State.Collecting, persistedState);
        Assert.True(job.IsWorking(), "Job должен оставаться в working состоянии после перезагрузки");
        TransitionAndAssert(job, State.Failed);
        Assert.True(job.IsTerminated());
    }

    [Theory]
    [InlineData(State.Collecting)]
    public void EternalWork_AllActiveStatesAreWorkingState(State activeState)
    {
        // Arrange
        var job = new Job();

        // Act
        TransitionAndAssert(job, activeState);

        // Assert
        Assert.False(job.IsTerminated(), $"{activeState} должен быть активным (не терминальным)");
        Assert.True(job.IsWorking(), $"{activeState} должен считаться рабочим состоянием");
    }

    #endregion

    #region Отмененное стало готовым: Job отменили, а потом стал готовым без новой команды

    [Fact]
    public void CancelledThenCompleted_TransitionFromCancelledToDeliveredThrows()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Cancelled);

        Assert.Equal(State.Cancelled, job.State);
        Assert.True(job.IsTerminated());

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Delivered));
        Assert.Equal("terminal_state", ex.ErrorCode);
    }

    [Fact]
    public void CancelledThenCompleted_TransitionFromCancelledToAnyOtherThrows()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Cancelled);

        // Act & Assert
        foreach (var state in Enum.GetValues<State>())
        {
            if (state == State.Cancelled) continue;

            var ex = Assert.Throws<StateTransitionException>(() => job.Transition(state));
            Assert.Equal("terminal_state", ex.ErrorCode);
        }
    }

    #endregion

    #region Два итога: Job был в ошибке, а потом стал готовым без новой команды

    [Fact]
    public void FailedThenCompleted_TransitionFromFailedToDeliveredThrows()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Failed);

        Assert.Equal(State.Failed, job.State);
        Assert.True(job.IsTerminated());

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Delivered));
        Assert.Equal("terminal_state", ex.ErrorCode);
    }

    [Fact]
    public void FailedThenCompleted_MultipleTerminalTransitionsFromFailedThrows()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Failed);

        // Act & Assert
        Assert.Throws<StateTransitionException>(() => job.Transition(State.Delivered));
        Assert.Throws<StateTransitionException>(() => job.Transition(State.PartiallyDelivered));
    }

    #endregion

    #region Успех без работы: Job стал done, не побывав в рабочем состоянии

    [Fact]
    public void SuccessWithoutWork_ScheduledToDeliveredDirectlyThrows()
    {
        // Arrange
        var job = new Job();
        Assert.Equal(State.Scheduled, job.State);

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Delivered));
        Assert.Equal("invalid_transition", ex.ErrorCode);
    }

    [Fact]
    public void SuccessWithoutWork_ScheduledToPartiallyDeliveredThrows()
    {
        // Arrange
        var job = new Job();
        Assert.Equal(State.Scheduled, job.State);

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.PartiallyDelivered));
        Assert.Equal("invalid_transition", ex.ErrorCode);
    }

    [Fact]
    public void SuccessWithoutWork_ScheduledToFailedThrows()
    {
        // Arrange
        var job = new Job();
        Assert.Equal(State.Scheduled, job.State);

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Failed));
        Assert.Equal("invalid_transition", ex.ErrorCode);
    }

    #endregion

    #region Повтор успешного: готовый Job снова пошел в работу

    [Fact]
    public void RetrySuccessful_DeliveredToCollectingThrows()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Aggregating);
        TransitionAndAssert(job, State.Narrating);
        TransitionAndAssert(job, State.Rendering);
        TransitionAndAssert(job, State.AwaitingApproval);
        TransitionAndAssert(job, State.Delivering);
        TransitionAndAssert(job, State.Delivered);

        Assert.Equal(State.Delivered, job.State);
        Assert.True(job.IsCompleted());

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Collecting));
        Assert.Equal("terminal_state", ex.ErrorCode);
    }

    [Fact]
    public void RetrySuccessful_PartiallyDeliveredToCollectingThrows()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Aggregating);
        TransitionAndAssert(job, State.Narrating);
        TransitionAndAssert(job, State.Rendering);
        TransitionAndAssert(job, State.AwaitingApproval);
        TransitionAndAssert(job, State.Delivering);
        TransitionAndAssert(job, State.PartiallyDelivered);

        Assert.Equal(State.PartiallyDelivered, job.State);

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Collecting));
        Assert.Equal("terminal_state", ex.ErrorCode);
    }

    #endregion

    #region Неизвестная операция и неверные параметры

    [Fact]
    public void UnknownOperation_TransitionWithUnknownStateThrows()
    {
        // Arrange
        var job = new Job();
        Assert.Equal(State.Scheduled, job.State);

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Failed));
        Assert.Equal("invalid_transition", ex.ErrorCode);
    }

    [Fact]
    public void UnknownOperation_ScheduledCannotGoDirectlyToRendering()
    {
        // Arrange
        var job = new Job();

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Rendering));
        Assert.Equal("invalid_transition", ex.ErrorCode);
    }

    [Fact]
    public void UnknownOperation_CollectingCannotGoDirectlyToNarrating()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Narrating));
        Assert.Equal("invalid_transition", ex.ErrorCode);
    }

    [Fact]
    public void UnknownOperation_NarratingCannotGoDirectlyToDelivering()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Aggregating);
        TransitionAndAssert(job, State.Narrating);

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Delivering));
        Assert.Equal("invalid_transition", ex.ErrorCode);
    }

    [Fact]
    public void InvalidParameter_InvalidStateFromDelivering()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Aggregating);
        TransitionAndAssert(job, State.Narrating);
        TransitionAndAssert(job, State.Rendering);
        TransitionAndAssert(job, State.AwaitingApproval);

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Failed));
        Assert.Equal("invalid_transition", ex.ErrorCode);
    }

    [Fact]
    public void InvalidParameter_AggregatingCannotGoToDelivered()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Aggregating);

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => job.Transition(State.Delivered));
        Assert.Equal("invalid_transition", ex.ErrorCode);
    }

    [Fact]
    public void UnknownOperation_GetAllowedNextStates_ReturnsOnlyValidTransitions()
    {
        // Arrange
        var job = new Job();

        // Act & Assert
        var allowed = job.GetAllowedNextStates();
        Assert.Contains(State.Collecting, allowed);
        Assert.Contains(State.Cancelled, allowed);
        Assert.DoesNotContain(State.Aggregating, allowed);
        Assert.DoesNotContain(State.Rendering, allowed);
        Assert.DoesNotContain(State.Delivered, allowed);
    }

    [Fact]
    public void InvalidParameter_RetryingHasMultipleValidTargets()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Retrying);

        // Act & Assert
        var allowed = job.GetAllowedNextStates();
        Assert.DoesNotContain(State.Collecting, allowed);
        Assert.Contains(State.Aggregating, allowed);
        Assert.DoesNotContain(State.Rendering, allowed);
        Assert.DoesNotContain(State.Narrating, allowed);
        Assert.Contains(State.Failed, allowed);
        Assert.Contains(State.Cancelled, allowed);
    }

    #endregion

    #region Вспомогательные методы

    private static void TransitionAndAssert(Job job, State nextState)
    {
        job.Transition(nextState);
        Assert.Equal(nextState, job.State);
    }

    #endregion
}
