using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain.Tools;

public class GrafanaDataCollectingTool : Tool, IRetryableTool
{
    public override string OperationName { get; } = "grafana_data_collecting";
    protected override ToolValidationResult ValidateParameters(object? parameters)
    {
        return ToolValidationResult.Success();
    }

    protected override Task<ToolResult> ExecuteCoreAsync(object? parameters, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(ToolResult.Ok());
    }
}