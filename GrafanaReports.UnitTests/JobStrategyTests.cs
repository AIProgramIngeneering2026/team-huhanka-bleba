using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Тесты для JobStrategy — описания последовательности стадий Job.
/// </summary>
public class JobStrategyTests
{
    #region GetStageByOperationName

    [Fact]
    public void GetStageByOperationName_Found_ReturnsCorrectStage()
    {
        // Arrange
        var stage1 = (State.Collecting, nameof(State.Collecting));
        var stage2 = (State.Aggregating, nameof(State.Aggregating));
        var strategy = new JobStrategy { Stages = [stage1, stage2] };

        // Act
        var result = strategy.GetStageByOperationName(nameof(State.Collecting));

        // Assert
        Assert.Equal(State.Collecting, result.ExecutingState);
        Assert.Equal(nameof(State.Collecting), result.ExecutingOperationName);
    }

    [Fact]
    public void GetStageByOperationName_LastStage_ReturnsCorrectStage()
    {
        // Arrange
        var stage1 = (State.Aggregating, nameof(State.Aggregating));
        var stage2 = (State.Delivered, nameof(State.Delivered));
        var strategy = new JobStrategy { Stages = [stage1, stage2] };

        // Act
        var result = strategy.GetStageByOperationName(nameof(State.Delivered));

        // Assert
        Assert.Equal(State.Delivered, result.ExecutingState);
        Assert.Equal(nameof(State.Delivered), result.ExecutingOperationName);
    }

    [Fact]
    public void GetStageByOperationName_NotFound_ThrowsInvalidOperationException()
    {
        // Arrange
        var strategy = new JobStrategy { Stages = [(State.Collecting, nameof(State.Collecting))] };

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => strategy.GetStageByOperationName("unknown"));
    }

    #endregion

    #region GetStageAfterOperationName

    [Fact]
    public void GetStageAfterOperationName_MiddleStage_ReturnsNextStage()
    {
        // Arrange
        var stage1 = (State.Collecting, nameof(State.Collecting));
        var stage2 = (State.Aggregating, nameof(State.Aggregating));
        var stage3 = (State.Rendering, nameof(State.Rendering));
        var strategy = new JobStrategy { Stages = [stage1, stage2, stage3] };

        // Act
        var result = strategy.GetStageAfterOperationName(nameof(State.Collecting));

        // Assert
        Assert.Equal(State.Aggregating, result.ExecutingState);
        Assert.Equal(nameof(State.Aggregating), result.ExecutingOperationName);
    }

    [Fact]
    public void GetStageAfterOperationName_LastStage_ThrowsInvalidOperationException()
    {
        // Arrange
        var strategy = new JobStrategy { Stages = [(State.Delivered, nameof(State.Delivered))] };

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => strategy.GetStageAfterOperationName(nameof(State.Delivered)));
    }

    [Fact]
    public void GetStageAfterOperationName_OnlyTwoStages_ReturnsSecond()
    {
        // Arrange
        var stage1 = (State.Collecting, nameof(State.Collecting));
        var stage2 = (State.Delivered, nameof(State.Delivered));
        var strategy = new JobStrategy { Stages = [stage1, stage2] };

        // Act
        var result = strategy.GetStageAfterOperationName(nameof(State.Collecting));

        // Assert
        Assert.Equal(State.Delivered, result.ExecutingState);
        Assert.Equal(nameof(State.Delivered), result.ExecutingOperationName);
    }

    #endregion

    #region Stages коллекция

    [Fact]
    public void Stages_EmptyArray_ReturnsEmpty()
    {
        // Arrange
        var strategy = new JobStrategy();

        // Act & Assert
        Assert.Empty(strategy.Stages);
    }

    [Fact]
    public void Stages_MultipleStages_ContainsAllStages()
    {
        // Arrange
        var stage1 = (State.Collecting, nameof(State.Collecting));
        var stage2 = (State.Aggregating, nameof(State.Aggregating));
        var strategy = new JobStrategy { Stages = [stage1, stage2] };

        // Act & Assert
        Assert.Equal(2, strategy.Stages.Length);
    }

    #endregion

    #region Edge cases

    [Fact]
    public void GetStageByOperationName_EmptyStages_ThrowsInvalidOperationException()
    {
        // Arrange
        var strategy = new JobStrategy();

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => strategy.GetStageByOperationName("any"));
    }

    [Fact]
    public void GetStageAfterOperationName_EmptyStages_ThrowsInvalidOperationException()
    {
        // Arrange
        var strategy = new JobStrategy();

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => strategy.GetStageAfterOperationName("any"));
    }

    [Fact]
    public void MultipleGetOperations_ReturnsConsistentResults()
    {
        // Arrange
        var stage1 = (State.Collecting, nameof(State.Collecting));
        var stage2 = (State.Aggregating, nameof(State.Aggregating));
        var strategy = new JobStrategy { Stages = [stage1, stage2] };

        // Act
        var result1 = strategy.GetStageByOperationName(nameof(State.Collecting));
        var result2 = strategy.GetStageByOperationName(nameof(State.Collecting));
        var afterResult = strategy.GetStageAfterOperationName(nameof(State.Collecting));

        // Assert
        Assert.Equal(result1, result2);
        Assert.Equal(State.Aggregating, afterResult.ExecutingState);
    }

    #endregion
}
