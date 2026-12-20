using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Провайдер журнала, который собирает все записи тестового прогона в память.
/// Подключается к логированию API через <see cref="ApiFactory"/>: тесты проверяют
/// содержание структурированных событий Job (наличие идентификаторов, кодов ошибок
/// и отсутствие секретов), не трогая консольный вывод.
/// </summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    /// <summary>Все записанные события в порядке записи.</summary>
    public IReadOnlyList<CapturedLog> Entries => _entries.ToArray();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _entries);

    public void Dispose() { }

    private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedLog> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            // Формируем текст записи: сообщение + пары «имя параметра — значение»
            // структурированных полей, чтобы тест мог искать и JobId, и CorrelationId.
            var parts = new List<string> { formatter(state, exception) };
            if (state is IEnumerable<KeyValuePair<string, object>> properties)
            {
                foreach (var (key, value) in properties)
                {
                    if (key != "{OriginalFormat}")
                        parts.Add($"{key}={value}");
                }
            }
            if (exception is not null)
                parts.Add(exception.Message);

            entries.Enqueue(new CapturedLog(category, logLevel, string.Join("; ", parts)));
        }
    }
}

/// <summary>Одна записанная запись журнала: категория, уровень и текст с полями.</summary>
public sealed record CapturedLog(string Category, LogLevel Level, string Text)
{
    public override string ToString() => $"[{Level}] {Category}: {Text}";
}