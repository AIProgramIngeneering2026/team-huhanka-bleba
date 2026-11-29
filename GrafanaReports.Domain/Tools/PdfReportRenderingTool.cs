using GrafanaReports.Domain.Entities;

namespace GrafanaReports.Domain.Tools;

public class PdfReportRenderingTool : Tool, IRetryableTool
{
    public override string OperationName { get; } = "pdf_report_rendering";
    protected override ToolValidationResult ValidateParameters(object? parameters)
    {
        return ToolValidationResult.Success();
    }

    protected override Task<ToolResult> ExecuteCoreAsync(object? parameters, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(ToolResult.Ok());
    }
}