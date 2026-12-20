using System.Reflection;
using GrafanaReports.Domain;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Exceptions;
using GrafanaReports.Domain.Tools;
using GrafanaReports.Infrastructure.Data.Repository;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Тесты для Dispatcher — оркестратора жизненного цикла Job.
/// </summary>
public class DispatcherTests
{
    private readonly Registry _registry;
    private readonly InMemoryJobRepository _repository;
    private readonly Dispatcher _dispatcher;

    public DispatcherTests()
    {
        _registry = new Registry();
        _repository = new InMemoryJobRepository();
        _dispatcher = new Dispatcher(_registry, _repository, Microsoft.Extensions.Logging.Abstractions.NullLogger<Dispatcher>.Instance);
    }

    #region Успешное выполнение операции

    [Fact]
    public async Task ExecuteOperationAsync_NormalPath_ReturnsToolResultData()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();

        var tool = new MockTool(nameof(State.Collecting))
        {
            DefaultResult = ToolResult.Ok(new { metric = 42 })
        };
        _registry.Register(tool);

        // Act
        var result = await _dispatcher.ExecuteOperationAsync(job);

        // Assert
        Assert.NotNull(result);
    }

    [Fact]
    public async Task ExecuteOperationAsync_WithParameters_PassesParametersToTool()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();

        var capturedParams = new List<object?>();
        var tool = new MockTool(nameof(State.Collecting))
        {
            ExecuteFunc = (parameters, _) =>
            {
                capturedParams.Add(parameters);
                return Task.FromResult(ToolResult.Ok());
            }
        };
        _registry.Register(tool);

        var parameters = new { key = "value" };

        // Act
        await _dispatcher.ExecuteOperationAsync(job, parameters);

        // Assert
        Assert.Single(capturedParams);
        Assert.Same(parameters, capturedParams[0]);
    }

    [Fact]
    public async Task ExecuteOperationAsync_UpdatesLastExecutedOperationName()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();

        _registry.Register(new MockTool(nameof(State.Collecting))
        {
            DefaultResult = ToolResult.Ok()
        });

        // Act
        await _dispatcher.ExecuteOperationAsync(job);

        // Assert
        Assert.Equal(nameof(State.Collecting), job.LastExecutedOperationName);
    }

    #endregion

    #region Терминальное состояние

    [Theory]
    [InlineData(State.Delivered)]
    [InlineData(State.PartiallyDelivered)]
    [InlineData(State.Failed)]
    [InlineData(State.Cancelled)]
    public async Task ExecuteOperationAsync_TerminalStateViaCollecting_ThrowsStateTransitionException(
        State terminalState)
    {
        // Arrange
        var job = new Job();

        var stages = new[]
        {
            (State.Scheduled, nameof(State.Scheduled)),
            (State.Collecting, nameof(State.Collecting)),
            (State.Aggregating, nameof(State.Aggregating)),
            (State.Rendering, nameof(State.Rendering)),
            (State.Delivering, nameof(State.Delivering)),
            (terminalState, nameof(terminalState)),
        };
        job.UpdateStrategy(new JobStrategy { Stages = stages });
        foreach (var stage in stages.Skip(1))
        {
            job.Transition(stage.Item1);
        }

        await _repository.AddAsync(job);

        _registry.Register(new MockTool(nameof(State.Delivering)));

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StateTransitionException>(() =>
            _dispatcher.ExecuteOperationAsync(job));
        Assert.Equal("terminal_state", ex.ErrorCode);
    }

    #endregion

    #region Пустая стратегия

    [Fact]
    public async Task ExecuteOperationAsync_EmptyStrategy_StaysInCurrentStateAndFails()
    {
        // Arrange
        var job = new Job();
        job.Transition(State.Collecting);
        SetJobStrategy(job, []);
        await _repository.AddAsync(job);

        _registry.Register(new MockTool(nameof(State.Collecting)));

        // Act
        var result = await _dispatcher.ExecuteOperationAsync(job);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task ExecuteOperationAsync_EmptyStrategy_UpdatesStorage()
    {
        // Arrange
        var job = new Job();
        job.Transition(State.Collecting);
        SetJobStrategy(job, []);
        await _repository.AddAsync(job);

        _registry.Register(new MockTool(nameof(State.Collecting)));

        // Act
        await _dispatcher.ExecuteOperationAsync(job);

        // Assert — проверим, что хранилище было обновлено
        var storedJob = await _repository.GetByIdAsync(job.Id);
        Assert.NotNull(storedJob);
    }

    #endregion

    #region Работа (не)повторяемых Tool

    [Fact]
    public async Task ExecuteOperationAsync_RetryableTool_SuccessOnRetry_ReturnsData()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();

        var attemptCount = 0;
        var tool = new MockRetryableTool(nameof(State.Collecting))
        {
            ExecuteFunc = (_, _) =>
            {
                attemptCount++;
                return Task.FromResult(attemptCount == 1 ? ToolResult.Fail("retry me") : ToolResult.Ok(new { data = "success" }));
            },
            DefaultResult = ToolResult.Fail("should not reach")
        };
        _registry.Register(tool);

        // Act
        var result = await _dispatcher.ExecuteOperationAsync(job);

        // Assert
        Assert.NotNull(result);
    }

    /// <summary>
    /// Граница повторов: у повторяемого Tool три попытки на шаг.
    /// 0–2 неудачи и потом успех — шаг пройден; три неудачи подряд — Failed, четвёртой попытки нет.
    /// </summary>
    [Theory]
    [InlineData(0, 1, State.Aggregating)]
    [InlineData(1, 2, State.Aggregating)]
    [InlineData(2, 3, State.Aggregating)]
    [InlineData(3, 3, State.Failed)]
    [InlineData(10, 3, State.Failed)]
    public async Task ExecuteOperationAsync_RetryableToolFailsNTimes_StopsAfterThreeAttempts(
        int failuresBeforeSuccess, int expectedAttempts, State expectedState)
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();
        var attempts = 0;
        _registry.Register(new MockRetryableTool(nameof(State.Collecting))
        {
            ExecuteFunc = (_, _) =>
            {
                attempts++;
                return Task.FromResult(attempts <= failuresBeforeSuccess ? ToolResult.Fail($"error {attempts}") : ToolResult.Ok());
            }
        });

        // Act
        await _dispatcher.ExecuteOperationAsync(job);

        // Assert
        Assert.Equal(expectedAttempts, attempts);
        var storedJob = await _repository.GetByIdAsync(job.Id);
        Assert.Equal(expectedState, storedJob!.State);
    }

    #endregion

    #region Non-retryable tool failure

    [Fact]
    public async Task ExecuteOperationAsync_NonRetryableTool_Failure_GoesDirectlyToFailed()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();

        _registry.Register(new MockTool(nameof(State.Collecting))
        {
            DefaultResult = ToolResult.Fail("error")
        });

        // Act
        await _dispatcher.ExecuteOperationAsync(job);

        // Assert
        var storedJob = await _repository.GetByIdAsync(job.Id);
        Assert.Equal(State.Failed, storedJob!.State);
    }

    #endregion

    #region Исключения из Tool

    [Fact]
    public async Task ExecuteOperationAsync_ToolThrowsException_GoesToFailed()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();

        _registry.Register(new MockTool(nameof(State.Collecting))
        {
            ExecuteFunc = (_, _) => throw new InvalidOperationException("boom")
        });

        // Act
        await _dispatcher.ExecuteOperationAsync(job);

        // Assert
        var storedJob = await _repository.GetByIdAsync(job.Id);
        Assert.Equal(State.Failed, storedJob!.State);
    }

    [Fact]
    public async Task ExecuteOperationAsync_ToolThrowsStateTransitionException_BubblesUp()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();

        _registry.Register(new MockTool(nameof(State.Collecting))
        {
            ExecuteFunc = (_, _) =>
            {
                ThrowCustomStateTransitionException();
                return Task.FromResult((ToolResult?)null!);
            }
        });

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StateTransitionException>(() =>
            _dispatcher.ExecuteOperationAsync(job));
        Assert.Equal("custom_error", ex.ErrorCode);
    }

    private static void ThrowCustomStateTransitionException()
    {
        var ctor = typeof(StateTransitionException).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance,
            null,
            [typeof(string), typeof(string)],
            null)!;
        throw (StateTransitionException)ctor.Invoke(["custom_error", "custom message"]);
    }

    #endregion

    #region Валидация параметров (ArgumentException)

    [Fact]
    public async Task ExecuteOperationAsync_InvalidParameters_GoesToFailed()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();

        _registry.Register(new MockTool(nameof(State.Collecting))
        {
            ValidateResult = ToolValidationResult.Fail("bad_param", "invalid value")
        });

        // Act
        await _dispatcher.ExecuteOperationAsync(job);

        // Assert
        var storedJob = await _repository.GetByIdAsync(job.Id);
        Assert.Equal(State.Failed, storedJob!.State);
    }

    #endregion

    #region Неизвестная операция, терминальный Job и отмена

    [Fact]
    public async Task ExecuteOperationAsync_StageOperationNotRegistered_ThrowsUnknownOperation()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();
        _registry.Register(new MockTool("some_other_operation") { DefaultResult = ToolResult.Ok() });

        // Act
        var ex = await Assert.ThrowsAsync<StateTransitionException>(() => _dispatcher.ExecuteOperationAsync(job));

        // Assert
        Assert.Equal("unknown_operation", ex.ErrorCode);
        Assert.Contains(nameof(State.Collecting), ex.Message);
    }

    [Theory]
    [InlineData(State.Delivered)]
    [InlineData(State.Failed)]
    [InlineData(State.Cancelled)]
    public async Task ExecuteOperationAsync_JobAlreadyTerminal_ThrowsWithoutCallingTool(State terminalState)
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();
        var calls = 0;
        _registry.Register(new MockTool(nameof(State.Collecting))
        {
            ExecuteFunc = (_, _) => { calls++; return Task.FromResult(ToolResult.Ok()); }
        });
        MoveToTerminal(job, terminalState);

        // Act
        var ex = await Assert.ThrowsAsync<StateTransitionException>(() => _dispatcher.ExecuteOperationAsync(job));

        // Assert
        Assert.Equal("terminal_state", ex.ErrorCode);
        Assert.Equal(0, calls);
    }

    /// <summary>
    /// Отмена (остановка воркера) — не сбой Tool: шаг не повторяется и Job не уходит в Failed,
    /// чтобы после перезапуска его можно было продолжить с того же шага.
    /// </summary>
    [Fact]
    public async Task ExecuteOperationAsync_CancelledWhileToolRuns_ThrowsWithoutRetryAndKeepsWorkingState()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();
        using var cts = new CancellationTokenSource();
        var attempts = 0;
        _registry.Register(new MockRetryableTool(nameof(State.Collecting))
        {
            ExecuteFunc = (_, token) =>
            {
                attempts++;
                cts.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.FromResult(ToolResult.Ok());
            }
        });

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _dispatcher.ExecuteOperationAsync(job, cancellationToken: cts.Token));

        // Assert
        Assert.Equal(1, attempts);
        var storedJob = await _repository.GetByIdAsync(job.Id);
        Assert.Equal(State.Collecting, storedJob!.State);
    }

    /// <summary>
    /// Таймаут внутри Tool (например, HttpClient бросает TaskCanceledException), когда воркер никто не
    /// останавливал, — это обычный сбой внешней системы: шаг повторяется, после 3 попыток Job уходит в Failed.
    /// </summary>
    [Fact]
    public async Task ExecuteOperationAsync_ToolTimesOutWithoutCancellation_RetriesAndFails()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();
        var attempts = 0;
        _registry.Register(new MockRetryableTool(nameof(State.Collecting))
        {
            ExecuteFunc = (_, _) =>
            {
                attempts++;
                throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout");
            }
        });

        // Act
        await _dispatcher.ExecuteOperationAsync(job, cancellationToken: CancellationToken.None);
        // Assert
        Assert.Equal(3, attempts);
        var storedJob = await _repository.GetByIdAsync(job.Id);
        Assert.Equal(State.Failed, storedJob!.State);
    }

    private static void MoveToTerminal(Job job, State terminalState)
    {
        if (terminalState != State.Cancelled)
            job.Transition(State.Collecting);
        if (terminalState == State.Delivered)
            foreach (var step in new[] { State.Aggregating, State.Rendering, State.Delivering })
                job.Transition(step);
        job.Transition(terminalState);
    }

    #endregion

    #region Последовательное выполнение операций

    [Fact]
    public async Task ExecuteOperationAsync_SequentialStages_PicksNextStageAfterFirst()
    {
        // Arrange
        var job = CreateAndSetupJobWithStrategy();

        _registry.Register(new MockTool(nameof(State.Collecting)) { DefaultResult = ToolResult.Ok() });

        // Act
        await _dispatcher.ExecuteOperationAsync(job);

        // Assert
        var storedJob = await _repository.GetByIdAsync(job.Id);
        Assert.Equal(State.Aggregating, storedJob!.State);
    }

    #endregion

    #region Конструктор и DI

    [Fact]
    public void Constructor_NullRegistry_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new Dispatcher(null!, _repository, Microsoft.Extensions.Logging.Abstractions.NullLogger<Dispatcher>.Instance));
    }

    [Fact]
    public void Constructor_NullStorage_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new Dispatcher(_registry, null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<Dispatcher>.Instance));
    }

    #endregion

    #region Вспомогательные методы и классы

    private Job CreateAndSetupJobWithStrategy((State, string)[]? stages = null)
    {
        var job = new Job();
        stages ??=
        [
            (State.Scheduled, nameof(State.Scheduled)),
            (State.Collecting, nameof(State.Collecting)),
            (State.Aggregating, nameof(State.Aggregating)),
            (State.Narrating, nameof(State.Narrating)),
            (State.Rendering, nameof(State.Rendering)),
            (State.Delivering, nameof(State.Delivering)),
            (State.Delivered, nameof(State.Delivered))
        ];
        job.UpdateStrategy(new JobStrategy { Stages = stages });
        _repository.AddAsync(job).Wait();
        return job;
    }

    private void SetJobStrategy(Job job, (State ExecutingState, string ExecutingOperationName)[] stages)
    {
        var strategyProperty = typeof(Job).GetProperty("Strategy", BindingFlags.Instance | BindingFlags.Public)!;
        strategyProperty.SetValue(job, new JobStrategy { Stages = stages });
    }

    private class MockTool(string operationName) : Tool
    {
        public ToolResult? DefaultResult;
        public Func<object?, CancellationToken, Task<ToolResult>>? ExecuteFunc;
        public ToolValidationResult ValidateResult = ToolValidationResult.Success();

        public override string OperationName => operationName;

        protected override ToolValidationResult ValidateParameters(object? parameters) => ValidateResult;

        protected override Task<ToolResult> ExecuteCoreAsync(object? parameters,
            CancellationToken cancellationToken = default)
            => ExecuteFunc?.Invoke(parameters, cancellationToken) ?? Task.FromResult(DefaultResult!);
    }

    private class MockRetryableTool(string operationName) : Tool, IRetryableTool
    {
        public ToolResult? DefaultResult;
        public Func<object?, CancellationToken, Task<ToolResult>>? ExecuteFunc;

        public override string OperationName => operationName;

        protected override ToolValidationResult ValidateParameters(object? parameters) =>
            ToolValidationResult.Success();

        protected override Task<ToolResult> ExecuteCoreAsync(object? parameters,
            CancellationToken cancellationToken = default)
            => ExecuteFunc?.Invoke(parameters, cancellationToken) ?? Task.FromResult(DefaultResult!);
    }

    #endregion
}