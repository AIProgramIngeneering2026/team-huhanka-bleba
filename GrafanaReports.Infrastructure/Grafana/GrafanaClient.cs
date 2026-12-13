using System.Net;
using System.Text;
using System.Text.Json;
using GrafanaReports.Domain.Grafana;

namespace GrafanaReports.Infrastructure.Grafana;

/// <summary>
/// Адаптер Grafana HTTP API: выполняет POST /api/ds/query и проверяет ответ по контракту.
///
/// Контракт успешного ответа (docs/tool-contract.md, grafana.collect):
///   - HTTP 200;
///   - заголовок Content-Type: application/json (иначе ответ считается нарушающим контракт);
///   - в теле есть объект "results" с записью на каждый refId, в ней "frames" —
///     непустой массив фреймов, каждый с "schema" и "data.values".
///
/// Ошибки:
///   - 401/403          -> upstream_rejected (Permanent);
///   - 404              -> dashboard_not_found (Permanent);
///   - 408/429/5xx      -> upstream_unavailable (Transient);
///   - прочие статусы, нарушение контракта заголовков или содержимого
///                       -> upstream_bad_response (Permanent);
///   - таймаут попытки, обрыв соединения -> timeout / upstream_unavailable (Transient);
///   - исчерпан общий бюджет времени    -> operation_timeout (Transient, но повтор уже не начинается).
///
/// Повторы: только Transient-ошибки, не более MaxAttempts попыток и не дольше
/// OperationTimeout — общий предел ожидания операции охватывает все попытки.
/// </summary>
public class GrafanaClient : IGrafanaClient
{
    private readonly HttpClient _http;
    private readonly GrafanaClientOptions _options;

    public GrafanaClient(HttpClient http, GrafanaClientOptions options)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public async Task<GrafanaQueryResult> QueryPanelDataAsync(
        GrafanaPanelQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.PanelIds.Count == 0)
        {
            throw new ArgumentException("Не запрошено ни одной панели.", nameof(query));
        }

        // Общий предел ожидания операции: охватывает все попытки. Когда бюджет исчерпан,
        // цикл повторов больше не начинает новые попытки.
        using var overallCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        overallCts.CancelAfter(_options.OperationTimeout);

        GrafanaApiException? lastTransient = null;
        for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
        {
            try
            {
                return await SendOnceAsync(query, overallCts.Token);
            }
            catch (GrafanaApiException ex) when (cancellationToken.IsCancellationRequested)
            {
                // Отменил вызывающая сторона (остановка воркера) — это не сбой Grafana, отмена уходит наверх.
                throw new OperationCanceledException(cancellationToken);
            }
            catch (GrafanaApiException ex) when (ex.IsTransient
                                                 && attempt < _options.MaxAttempts
                                                 && !overallCts.Token.IsCancellationRequested)
            {
                // Временный сбой — запоминаем и повторяем в пределах лимита попыток и общего времени.
                lastTransient = ex;
            }
        }

        // Попытки закончились: бросаем последнюю временную ошибку (она и есть итог операции).
        throw lastTransient ?? new GrafanaApiException(
            "operation_timeout",
            $"Исчерпан общий лимит ожидания операции Grafana ({_options.OperationTimeout.TotalSeconds:0.#} с).",
            GrafanaApiErrorKind.Transient);
    }

    private async Task<GrafanaQueryResult> SendOnceAsync(GrafanaPanelQuery query, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ds/query");
        request.Content = new StringContent(BuildPayload(query), Encoding.UTF8, "application/json");
        if (!string.IsNullOrEmpty(_options.ApiKey))
        {
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {_options.ApiKey}");
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Таймаут попытки (HttpClient.Timeout) или срабатывание общего бюджета ожидания —
            // сбой ожидания, возвращаем Transient-ошибку по контракту. Отмену вызывающей стороны
            // QueryPanelDataAsync распознаёт по своему токену и пробрасывает наверх.
            throw new GrafanaApiException(
                "timeout",
                $"Grafana не ответила за отведённое время ({_options.RequestTimeout.TotalSeconds:0.#} с на попытку).",
                GrafanaApiErrorKind.Transient);
        }
        catch (HttpRequestException)
        {
            throw new GrafanaApiException(
                "upstream_unavailable",
                "Соединение с Grafana разорвано.",
                GrafanaApiErrorKind.Transient);
        }

        using (response)
        {
            // Тело читаем целиком до разбора: нарушение контракта определяется уже по прочитанному ответу.
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            switch ((int)response.StatusCode)
            {
                case 401:
                case 403:
                    throw new GrafanaApiException(
                        "upstream_rejected",
                        $"Grafana отклонила запрос: {(int)response.StatusCode} — сервисный аккаунт потерял доступ.",
                        GrafanaApiErrorKind.Permanent, (int)response.StatusCode);
                case 404:
                    throw new GrafanaApiException(
                        "dashboard_not_found",
                        "Дашборд не найден в Grafana (404).",
                        GrafanaApiErrorKind.Permanent, 404);
            }

            if (response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
                || (int)response.StatusCode >= 500)
            {
                throw new GrafanaApiException(
                    "upstream_unavailable",
                    $"Grafana вернула {(int)response.StatusCode}.",
                    GrafanaApiErrorKind.Transient, (int)response.StatusCode);
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new GrafanaApiException(
                    "upstream_bad_response",
                    $"Grafana вернула неожиданный статус {(int)response.StatusCode}.",
                    GrafanaApiErrorKind.Permanent, (int)response.StatusCode);
            }

            // Контракт ответа: JSON. Тело при этом полностью прочитано — нарушение именно в заголовке.
            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (contentType != "application/json")
            {
                throw new GrafanaApiException(
                    "upstream_bad_response",
                    $"Ответ нарушает контракт: ожидался Content-Type: application/json, получен '{contentType ?? "нет заголовка"}'.",
                    GrafanaApiErrorKind.Permanent, 200);
            }

            return ParseBody(query, body);
        }
    }

    /// <summary>
    /// Проверка содержимого: 200 + правильный заголовок ещё не означают, что данные правильные.
    /// В "results" должен быть ответ на каждый refId, "frames" — непустой массив,
    /// каждый фрейм — с "schema" и "data.values".
    /// </summary>
    private static GrafanaQueryResult ParseBody(GrafanaPanelQuery query, string body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new GrafanaApiException(
                "upstream_bad_response",
                "Ответ нарушает контракт: тело ответа не является JSON.",
                GrafanaApiErrorKind.Permanent, 200);
        }

        using (document)
        {
            if (!document.RootElement.TryGetProperty("results", out var results)
                || results.ValueKind != JsonValueKind.Object)
            {
                throw new GrafanaApiException(
                    "upstream_bad_response",
                    "Ответ нарушает контракт: в теле нет объекта 'results'.",
                    GrafanaApiErrorKind.Permanent, 200);
            }

            var panels = new List<GrafanaPanelData>(query.PanelIds.Count);
            foreach (var panelId in query.PanelIds)
            {
                var refId = $"p{panelId}";
                panels.Add(ParsePanel(results, refId, panelId));
            }

            return new GrafanaQueryResult(panels);
        }
    }

    private static GrafanaPanelData ParsePanel(JsonElement results, string refId, int panelId)
    {
        if (!results.TryGetProperty(refId, out var panelResult)
            || panelResult.ValueKind != JsonValueKind.Object
            || !panelResult.TryGetProperty("frames", out var frames)
            || frames.ValueKind != JsonValueKind.Array)
        {
            throw new GrafanaApiException(
                "upstream_bad_response",
                $"Ответ нарушает контракт: для панели {refId} нет массива 'frames'.",
                GrafanaApiErrorKind.Permanent, 200);
        }

        // Допустимые статус и заголовки, но данных нет — это ошибочное содержимое:
        // повтор не поможет, operation не может считаться выполненной.
        if (frames.GetArrayLength() == 0)
        {
            throw new GrafanaApiException(
                "upstream_bad_response",
                $"Grafana вернула пустые данные панели {refId}: 'frames' пуст.",
                GrafanaApiErrorKind.Permanent, 200);
        }

        var points = 0;
        foreach (var frame in frames.EnumerateArray())
        {
            if (!frame.TryGetProperty("schema", out _)
                || !frame.TryGetProperty("data", out var data)
                || !data.TryGetProperty("values", out var values)
                || values.ValueKind != JsonValueKind.Array)
            {
                throw new GrafanaApiException(
                    "upstream_bad_response",
                    $"Ответ нарушает контракт: фрейм панели {refId} без 'schema' или 'data.values'.",
                    GrafanaApiErrorKind.Permanent, 200);
            }

            // Точка временного ряда — один отсчёт по времени: в фрейме считаем самую длинную колонку,
            // между фреймами (отдельными сериями) — суммируем.
            var framePoints = 0;
            foreach (var column in values.EnumerateArray())
            {
                if (column.ValueKind == JsonValueKind.Array)
                {
                    framePoints = Math.Max(framePoints, column.GetArrayLength());
                }
            }

            points += framePoints;
        }

        return new GrafanaPanelData(panelId, frames.GetArrayLength(), points);
    }

    private static string BuildPayload(GrafanaPanelQuery query)
    {
        var payload = new
        {
            from = query.From.ToUnixTimeMilliseconds().ToString(),
            to = query.To.ToUnixTimeMilliseconds().ToString(),
            queries = query.PanelIds.Select(id => new { datasourceType = "prometheus", refId = $"p{id}" }).ToArray()
        };
        return JsonSerializer.Serialize(payload);
    }
}
