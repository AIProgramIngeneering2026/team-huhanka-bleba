using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using GrafanaReports.API.Middleware;
using GrafanaReports.API.Settings;
using GrafanaReports.Application;
using GrafanaReports.Domain.Observability;
using GrafanaReports.Infrastructure;
using GrafanaReports.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// Журнал — по одной JSON-записи на строку: время (UTC), уровень, сообщение и поля события (JobId, CorrelationId, ...).
// Консольный журнал по умолчанию время не пишет, а без него события одной Job нельзя выстроить по порядку.
builder.Logging.AddJsonConsole(options =>
{
    options.UseUtcTimestamp = true;
    options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    options.JsonWriterOptions = new JsonWriterOptions
    {
        // Без этого кириллица в журнале превращается в \uXXXX.
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };
});

// Add services to the container.
builder.Services.AddControllers();

// Единый формат ошибок: любой ответ 4xx/5xx без тела (401/403 от авторизации, неизвестный маршрут,
// необработанное исключение) получает тело ProblemDetails (RFC 7807), как и ошибки из контроллеров.
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();

var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
builder.Services.AddSwaggerGen(options =>
{
    if (File.Exists(xmlPath))
        options.IncludeXmlComments(xmlPath);

    // Add JWT auth to Swagger
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter 'Bearer' [space] and then your token"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// JWT Configuration
var jwtSection = builder.Configuration.GetSection("Jwt");
builder.Services.Configure<JwtSettings>(jwtSection);
var jwtSettings = new JwtSettings();
jwtSection.Bind(jwtSettings);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.Secret)),
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
        options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = context =>
            {
                if (context.Exception.GetType() == typeof(SecurityTokenExpiredException))
                {
                    context.Response.Headers.Append("Token-Expired", "true");
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("AdministratorOnly", policy => policy.RequireRole("Administrator"))
    .AddPolicy("ViewerOrAdministrator", policy =>
        policy.RequireRole("Administrator", "Viewer"));

// Correlation ID текущего запроса: middleware подставляет значение заголовка
// X-Correlation-ID (или генерирует его), контроллеры читают через этот порт.
builder.Services.AddScoped<ICorrelationContext, CorrelationContext>();

// Custom layers
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

// Схема БД создаётся и обновляется миграциями при старте приложения.
// Ошибка наложения не роняет приложение: оно стартует и живёт даже при недоступной БД —
// об этом сообщает readiness (не готов), а liveness остаётся живым.
using (var scope = app.Services.CreateScope())
{
    try
    {
        scope.ServiceProvider.GetRequiredService<DatabaseMigrator>().Migrate();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex,
            "Не удалось наложить миграции при старте: приложение продолжит работу, readiness будет отчётить неготовность.");
    }
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Correlation ID: каждый запрос получает свой идентификатор, он возвращается
// в заголовке ответа и попадает в записи журнала, связанные с обработкой запроса.
// Стоит снаружи обработчика исключений, чтобы итог запроса (в том числе 500) тоже попал в журнал.
app.UseMiddleware<CorrelationIdMiddleware>();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

// Состояние сервиса (практика 7.3):
//   /health/live  — liveness: процесс жив, зависимостей не проверяет;
//                   временная недоступность БД НЕ делает его неживым.
//   /health/ready — readiness: готовность принимать работу; не готов,
//                   если БД, обязательная для приёма Job, недоступна.
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    // Liveness не проверяет зависимости: процесс жив, пока отвечает API.
    // Временная недоступность БД не должна делать Pod/контейнер «неживым».
    Predicate = _ => false
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.Run();

/// <summary>
/// Точка входа API. Объявлена public partial, чтобы интеграционные тесты могли поднять приложение через WebApplicationFactory.
/// </summary>
public partial class Program;
