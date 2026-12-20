using GrafanaReports.Domain.Observability;

namespace GrafanaReports.API.Middleware;

/// <summary>
/// Назначает каждому HTTP-запросу correlation ID:
///   1. берёт значение заголовка <c>X-Correlation-ID</c>, если клиент его передал и оно допустимо:
///      до <see cref="MaxLength"/> символов, только латинские буквы, цифры и «-», «_», «.», «:»;
///   2. иначе генерирует новый GUID;
///   3. возвращает его в ответе тем же заголовком и кладёт в ambient-контекст
///      (<see cref="CurrentCorrelation"/>), откуда его читают контроллеры и журнал.
///
/// По завершении запроса пишет единый событийный лог-запись (метод, путь, код
/// состояния, correlation ID). Тело запроса и заголовки авторизации в журнал не пишутся.
/// </summary>
public sealed class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-ID";

    /// <summary>
    /// Предельная длина ID от клиента. Значение сохраняется в Job (колонка на 256 символов):
    /// без ограничения PostgreSQL отклонил бы запись и создание Job закончилось бы ответом 500.
    /// </summary>
    public const int MaxLength = 128;

    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var provided = context.Request.Headers[HeaderName]
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
        var correlationId = IsValid(provided) ? provided! : Guid.NewGuid().ToString("D");

        CurrentCorrelation.Value = correlationId;
        context.Response.Headers[HeaderName] = correlationId;

        try
        {
            await _next(context);
        }
        finally
        {
            CurrentCorrelation.Value = null;
        }

        _logger.HttpRequestCompleted(
            context.Request.Method, context.Request.Path, context.Response.StatusCode, correlationId);
    }

    private static bool IsValid(string? value) =>
        value is { Length: > 0 and <= MaxLength }
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');
}