using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain.Tools;

public class ReportDeliveringTool : Tool, IRetryableTool
{
    public override string OperationName { get; } = "report_delivering";
    protected override ToolValidationResult ValidateParameters(object? parameters)
    {
        return ToolValidationResult.Success();
    }

    protected override Task<ToolResult> ExecuteCoreAsync(object? parameters, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(ToolResult.Ok());
    }
}