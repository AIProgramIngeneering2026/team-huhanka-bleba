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

    #region Разрешённые следующие состояния
    // Отдельные недопустимые переходы (Scheduled → Rendering и т. п.) проверяет полная таблица в JobTransitionTableTests.

    [Fact]
    public void GetAllowedNextStates_NewJob_ReturnsCollectingAndCancelled()
    {
        // Arrange
        var job = new Job();

        // Act
        var allowed = job.GetAllowedNextStates();

        // Assert
        Assert.Equal([State.Collecting, State.Cancelled], allowed.Order());
    }

    [Fact]
    public void GetAllowedNextStates_RetryingAfterCollecting_ReturnsTargetsOfCollecting()
    {
        // Arrange
        var job = new Job();
        TransitionAndAssert(job, State.Collecting);
        TransitionAndAssert(job, State.Retrying);

        // Act
        var allowed = job.GetAllowedNextStates();

        // Assert
        Assert.Equal([State.Aggregating, State.Retrying, State.Failed, State.Cancelled], allowed.Order());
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
