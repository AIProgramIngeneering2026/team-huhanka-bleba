using GrafanaReports.Domain;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Exceptions;
using GrafanaReports.Domain.Tools;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Тесты для Registry — реестра операций (Tool).
/// </summary>
public class RegistryTests
{
    #region Register

    [Fact]
    public void Register_ValidTool_AddsToRegistry()
    {
        // Arrange
        var registry = new Registry();
        var tool = new MockTool("test_operation");

        // Act
        registry.Register(tool);

        // Assert
        Assert.True(registry.HasTool("test_operation"));
    }

    [Fact]
    public void Register_NullTool_ThrowsArgumentNullException()
    {
        // Arrange
        var registry = new Registry();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => registry.Register(null!));
    }

    [Fact]
    public void Register_DuplicateOperationName_ReplacesPreviousTool()
    {
        // Arrange
        var registry = new Registry();
        var tool1 = new MockTool("operation");
        var tool2 = new MockTool("operation");

        registry.Register(tool1);

        // Act
        registry.Register(tool2);

        // Assert
        var retrieved = registry.GetTool("operation");
        Assert.Same(tool2, retrieved);
    }

    [Fact]
    public void Register_MultipleTools_AllRegistered()
    {
        // Arrange
        var registry = new Registry();

        // Act
        registry.Register(new MockTool("op1"));
        registry.Register(new MockTool("op2"));
        registry.Register(new MockTool("op3"));

        // Assert
        Assert.True(registry.HasTool("op1"));
        Assert.True(registry.HasTool("op2"));
        Assert.True(registry.HasTool("op3"));
    }

    #endregion

    #region GetTool

    [Fact]
    public void GetTool_ExistingOperation_ReturnsTool()
    {
        // Arrange
        var registry = new Registry();
        var tool = new MockTool("my_operation");
        registry.Register(tool);

        // Act
        var result = registry.GetTool("my_operation");

        // Assert
        Assert.Same(tool, result);
    }

    [Fact]
    public void GetTool_NonExistingOperation_ThrowsStateTransitionException()
    {
        // Arrange
        var registry = new Registry();
        registry.Register(new MockTool("some_op"));

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => registry.GetTool("unknown_op"));
        Assert.Equal("unknown_operation", ex.ErrorCode);
    }

    /// <summary>
    /// Имя операции сравнивается точно: регистр, пробелы и похожие имена — это другая операция.
    /// Так опечатка в стратегии превращается в понятную ошибку unknown_operation, а не в чужой Tool.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Grafana_Data_Collecting")]
    [InlineData("grafana_data_collecting ")]
    [InlineData(" grafana_data_collecting")]
    [InlineData("grafana-data-collecting")]
    [InlineData("grafana_data")]
    public void GetTool_NameDiffersFromRegistered_ThrowsUnknownOperation(string operationName)
    {
        // Arrange
        var registry = new Registry();
        registry.Register(new MockTool("grafana_data_collecting"));

        // Act
        var ex = Assert.Throws<StateTransitionException>(() => registry.GetTool(operationName));

        // Assert
        Assert.Equal("unknown_operation", ex.ErrorCode);
        Assert.False(registry.HasTool(operationName));
    }

    [Fact]
    public void GetTool_NonExistingOperation_ErrorMessageContainsOperationName()
    {
        // Arrange
        var registry = new Registry();

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => registry.GetTool("missing_op"));
        Assert.Contains("missing_op", ex.Message);
    }

    [Fact]
    public void GetTool_RegisteredTool_CanExecute()
    {
        // Arrange
        var registry = new Registry();
        var tool = new MockTool("exec_op");
        registry.Register(tool);

        // Act
        var result = registry.GetTool("exec_op");

        // Assert
        Assert.NotNull(result);
        Assert.Equal("exec_op", result.OperationName);
    }

    #endregion

    #region HasTool

    [Fact]
    public void HasTool_ExistingOperation_ReturnsTrue()
    {
        // Arrange
        var registry = new Registry();
        registry.Register(new MockTool("existing"));

        // Act & Assert
        Assert.True(registry.HasTool("existing"));
    }

    [Fact]
    public void HasTool_NonExistingOperation_ReturnsFalse()
    {
        // Arrange
        var registry = new Registry();

        // Act & Assert
        Assert.False(registry.HasTool("non_existing"));
    }

    [Fact]
    public void HasTool_EmptyRegistry_ReturnsFalseForAll()
    {
        // Arrange
        var registry = new Registry();

        // Act & Assert
        Assert.False(registry.HasTool("anything"));
    }

    #endregion

    #region Empty registry behavior

    [Fact]
    public void GetTool_EmptyRegistry_ThrowsStateTransitionException()
    {
        // Arrange
        var registry = new Registry();

        // Act & Assert
        var ex = Assert.Throws<StateTransitionException>(() => registry.GetTool("any_operation"));
        Assert.Equal("unknown_operation", ex.ErrorCode);
    }

    [Fact]
    public void HasTool_EmptyRegistry_ReturnsFalse()
    {
        // Arrange
        var registry = new Registry();

        // Act & Assert
        Assert.False(registry.HasTool("any_operation"));
    }

    #endregion

    #region Operation name uniqueness

    [Fact]
    public void Register_SameNameMultipleTimes_LastOneWins()
    {
        // Arrange
        var registry = new Registry();
        var tool1 = new MockTool("dup");
        var tool2 = new MockTool("dup");

        registry.Register(tool1);
        Assert.True(registry.HasTool("dup"));

        // Act
        registry.Register(tool2);

        // Assert
        var result = registry.GetTool("dup");
        Assert.Same(tool2, result);
    }

    [Fact]
    public void Register_DifferentNames_AllUnique()
    {
        // Arrange
        var registry = new Registry();

        // Act
        registry.Register(new MockTool("alpha"));
        registry.Register(new MockTool("beta"));
        registry.Register(new MockTool("gamma"));

        // Assert — все операции уникальны и доступны
        Assert.True(registry.HasTool("alpha"));
        Assert.True(registry.HasTool("beta"));
        Assert.True(registry.HasTool("gamma"));

        var alpha = registry.GetTool("alpha");
        var beta = registry.GetTool("beta");
        var gamma = registry.GetTool("gamma");

        Assert.NotSame(alpha, beta);
        Assert.NotSame(beta, gamma);
    }

    #endregion

    #region Вспомогательный класс

    private class MockTool(string operationName) : Tool
    {
        public override string OperationName => operationName;

        protected override ToolValidationResult ValidateParameters(object? parameters) =>
            ToolValidationResult.Success();

        protected override Task<ToolResult> ExecuteCoreAsync(object? parameters, CancellationToken cancellationToken = default)
            => Task.FromResult(ToolResult.Ok());
    }

    #endregion
}
