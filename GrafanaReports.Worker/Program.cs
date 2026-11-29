using GrafanaReports.Application;
using GrafanaReports.Infrastructure;
using GrafanaReports.Worker;

var builder = Host.CreateApplicationBuilder(args);

// Add services to the container.
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddHostedService<BackgroundWorker>();

var host = builder.Build();
host.Run();
