using GrafanaReports.Domain;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Tools;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Контракт базового класса Tool: сначала проверка параметров, потом выполнение.
/// Проверяем через spy-Tool, который считает вызовы ExecuteCoreAsync: при неверных параметрах
/// операция не должна запускаться вовсе.
/// </summary>
public class ToolTests
{
    /// <summary>
    /// Неверные параметры для отчётного Tool: нет объекта, не тот тип, пустой дашборд, перевёрнутый период.
    /// </summary>
    public static TheoryData<string, object?> InvalidParameters => new()
    {
        { "параметров нет", null },
        { "не тот тип", "dashboard=abc" },
        { "пустой uid дашборда", new ReportParameters("", Today, Today.AddDays(1)) },
        { "uid из пробелов", new ReportParameters("   ", Today, Today.AddDays(1)) },
        { "период задом наперёд", new ReportParameters("abc", Today.AddDays(1), Today) },
        { "пустой период", new ReportParameters("abc", Today, Today) }
    };

    [Theory]
    [MemberData(nameof(InvalidParameters))]
    public async Task ExecuteAsync_InvalidParameters_ThrowsArgumentExceptionWithoutRunningOperation(
        string invalidCase, object? parameters)
    {
        // Arrange
        var tool = new SpyReportTool();

        // Act
        var ex = await Record.ExceptionAsync(() => tool.ExecuteAsync(parameters));

        // Assert
        Assert.True(ex is ArgumentException, $"{invalidCase}: ожидали ArgumentException, получили {ex?.GetType().Name ?? "успех"}");
        Assert.Equal(0, tool.ExecuteCoreCalls);
    }

    [Fact]
    public async Task ExecuteAsync_ValidParameters_RunsOperationOnceWithSameParameters()
    {
        // Arrange
        var tool = new SpyReportTool();
        var parameters = new ReportParameters("abc", Today, Today.AddDays(7));

        // Act
        var result = await tool.ExecuteAsync(parameters);

        // Assert
        Assert.True(result.Success);
        Assert.Equal(1, tool.ExecuteCoreCalls);
        Assert.Same(parameters, tool.LastParameters);
    }

    [Fact]
    public async Task ExecuteAsync_OperationReturnsFail_ReturnsFailWithoutThrowing()
    {
        // Arrange
        var tool = new SpyReportTool { Result = ToolResult.Fail("grafana недоступна") };

        // Act
        var result = await tool.ExecuteAsync(new ReportParameters("abc", Today, Today.AddDays(1)));

        // Assert
        Assert.False(result.Success);
        Assert.Equal("grafana недоступна", result.Error);
    }

    [Fact]
    public async Task ExecuteAsync_CancelledToken_PassesTokenToOperation()
    {
        // Arrange
        var tool = new SpyReportTool();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        await tool.ExecuteAsync(new ReportParameters("abc", Today, Today.AddDays(1)), cts.Token);

        // Assert
        Assert.True(tool.LastToken.IsCancellationRequested);
    }

    /// <summary>
    /// Настоящие Tool отчёта: имя операции совпадает со строкой стратегии; все шаги ходят во внешние
    /// системы (Grafana, хранилище), поэтому все помечены как повторяемые.
    /// </summary>
    public static TheoryData<Tool, string, bool> ReportTools => new()
    {
        { new GrafanaDataCollectingTool(new EmptyGrafanaClient()), "grafana_data_collecting", true },
        { new PointDataAggregatingTool(), "point_data_aggregating", true },
        { new PdfReportRenderingTool(), "pdf_report_rendering", true }
    };

    [Theory]
    [MemberData(nameof(ReportTools))]
    public void OperationName_ReportTool_MatchesStrategyNameAndRetryPolicy(Tool tool, string expectedName, bool expectedRetryable)
    {
        // Act
        var name = tool.OperationName;
        var retryable = tool is IRetryableTool;

        // Assert
        Assert.Equal(expectedName, name);
        Assert.Equal(expectedRetryable, retryable);
    }

    private static readonly DateOnly Today = new(2026, 12, 6);

    /// <summary>Клиент-заглушка для проверки имени операции: внешние вызовы здесь не выполняются.</summary>
    private sealed class EmptyGrafanaClient : GrafanaReports.Domain.Grafana.IGrafanaClient
    {
        public Task<GrafanaReports.Domain.Grafana.GrafanaQueryResult> QueryPanelDataAsync(
            GrafanaReports.Domain.Grafana.GrafanaPanelQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GrafanaReports.Domain.Grafana.GrafanaQueryResult(
                Array.Empty<GrafanaReports.Domain.Grafana.GrafanaPanelData>()));
    }

    private sealed record ReportParameters(string DashboardUid, DateOnly From, DateOnly To);

    /// <summary>
    /// Spy: настоящая валидация отчётных параметров + счётчик вызовов операции.
    /// </summary>
    private sealed class SpyReportTool : Tool
    {
        public int ExecuteCoreCalls { get; private set; }
        public object? LastParameters { get; private set; }
        public CancellationToken LastToken { get; private set; }
        public ToolResult Result { get; init; } = ToolResult.Ok();

        public override string OperationName => "spy_report";

        protected override ToolValidationResult ValidateParameters(object? parameters) => parameters switch
        {
            not ReportParameters => ToolValidationResult.Fail("parameters", "ожидались параметры отчёта"),
            ReportParameters p when string.IsNullOrWhiteSpace(p.DashboardUid) =>
                ToolValidationResult.Fail(nameof(p.DashboardUid), "пустой uid"),
            ReportParameters p when p.From >= p.To => ToolValidationResult.Fail(nameof(p.From), "период пустой или перевёрнут"),
            _ => ToolValidationResult.Success()
        };

        protected override Task<ToolResult> ExecuteCoreAsync(object? parameters, CancellationToken cancellationToken = default)
        {
            ExecuteCoreCalls++;
            LastParameters = parameters;
            LastToken = cancellationToken;
            return Task.FromResult(Result);
        }
    }
}
