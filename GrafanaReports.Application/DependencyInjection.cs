using GrafanaReports.Domain;
using GrafanaReports.Domain.Grafana;
using GrafanaReports.Domain.Observability;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Domain.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace GrafanaReports.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Correlation ID нужен сервису анализа; в API он регистрируется middleware,
        // здесь — запасная реализация, читающая ambient-значение (регистрация API важнее).
        if (services.FirstOrDefault(d => d.ServiceType == typeof(ICorrelationContext)) is null)
            services.AddScoped<ICorrelationContext, CorrelationContext>();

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
            // Практика 8: mock-агент анализа завершённых Job — Tool с заранее
            // подготовленными ответами, без LLM и внешних вызовов. Экземпляр
            // общий (singleton Registry), режим поведения настраивается в тестах.
            registry.Register(new MockJobAnalysisTool());
            return registry;
        });

        // Dispatcher работает с репозиторием, а он живёт в scope запроса или задачи воркера.
        services.AddScoped<Dispatcher>();

        // Сценарий «агент предлагает — оператор решает».
        services.AddScoped<JobAnalysisService>();

        return services;
    }
}
