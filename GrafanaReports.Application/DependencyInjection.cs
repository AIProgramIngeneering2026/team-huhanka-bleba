using GrafanaReports.Domain;
using GrafanaReports.Domain.Grafana;
using GrafanaReports.Domain.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace GrafanaReports.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Registry один на приложение: набор Tool не меняется во время работы.
        services.AddSingleton(sp =>
        {
            var registry = new Registry();
            // Внешние вызовы идут через адаптеры: IGrafanaClient регистрирует Infrastructure
            // (адрес и токен подставляются из конфигурации, в тестах — fake-сервис).
            registry.Register(new GrafanaDataCollectingTool(sp.GetRequiredService<IGrafanaClient>()));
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
