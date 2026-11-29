using Microsoft.Extensions.DependencyInjection;

namespace GrafanaReports.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        return services;
    }
}
