using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain.Tools;

public class PointDataAggregatingTool : Tool, IRetryableTool
{
    public override string OperationName { get; } = "point_data_aggregating";
    protected override ToolValidationResult ValidateParameters(object? parameters)
    {
        return ToolValidationResult.Success();
    }

    protected override Task<ToolResult> ExecuteCoreAsync(object? parameters, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(ToolResult.Ok());
    }
}