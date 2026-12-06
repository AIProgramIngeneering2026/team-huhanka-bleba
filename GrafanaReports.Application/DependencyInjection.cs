using GrafanaReports.Domain;
using GrafanaReports.Domain.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace GrafanaReports.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Registry один на приложение: набор Tool не меняется во время работы.
        services.AddSingleton(_ =>
        {
            var registry = new Registry();
            registry.Register(new GrafanaDataCollectingTool());
            registry.Register(new PointDataAggregatingTool());
            registry.Register(new PdfReportRenderingTool());
            registry.Register(new ReportDeliveringTool());
            return registry;
        });

        // Dispatcher работает с репозиторием, а он живёт в scope запроса или задачи воркера.
        services.AddScoped<Dispatcher>();

        return services;
    }
}
