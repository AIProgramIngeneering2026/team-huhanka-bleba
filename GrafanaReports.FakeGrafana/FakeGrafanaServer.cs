using System.Net;
using System.Text;
using System.Text.Json;

namespace GrafanaReports.FakeGrafana;

/// <summary>
/// Управляемый fake Grafana HTTP API для тестов внешней интеграции.
/// Поднимает настоящий HTTP-сервер на localhost (без учётных данных поставщика)
/// и по скрипту воспроизводит: успешный ответ, временные и постоянные сбои,
/// нарушение контракта (статус, заголовки, содержимое), медленный или зависший ответ.
/// </summary>
public sealed class FakeGrafanaServer : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly Queue<Func<ReceivedRequest, Task<HttpResponseMessage>>> _script = new();
    private readonly List<ReceivedRequest> _requests = new();
    private readonly object _sync = new();

    /// <summary>Базовый адрес fake-сервиса: подставляется в адрес зависимости адаптера.</summary>
    public string BaseUrl { get; }

    /// <summary>Все запросы, дошедшие до fake (метод, путь, заголовки, прочитанное тело).</summary>
    public IReadOnlyList<ReceivedRequest> Requests
    {
        get { lock (_sync) return _requests.ToArray(); }
    }

    public int RequestCount
    {
        get { lock (_sync) return _requests.Count; }
    }

    public FakeGrafanaServer()
    {
        var port = GetFreePort();
        BaseUrl = $"http://127.0.0.1:{port}";
        _listener.Prefixes.Add(BaseUrl + "/");
        _listener.Start();
        _loop = Task.Run(AcceptLoopAsync);
    }

    /// <summary>
    /// Добавляет следующий ответ в скрипт. Респондер получает записанный запрос
    /// (в том числе прочитанное тело) и может задержать ответ или вернуть сбой.
    /// </summary>
    public void Enqueue(Func<ReceivedRequest, Task<HttpResponseMessage>> responder)
    {
        lock (_sync) _script.Enqueue(responder);
    }

    public void Enqueue(HttpResponseMessage response) => Enqueue(_ => Task.FromResult(response));

    /// <summary>Когда скрипт закончился, последний заскриптованный ответ повторяется (sticky).</summary>
    public void RepeatLastResponse()
    {
        lock (_sync)
        {
            if (_script.Count > 0)
            {
                var last = _script.ToArray()[^1];
                for (var i = 0; i < 100; i++) _script.Enqueue(last);
            }
        }
    }

    /// <summary>Очищает очередь ответов: тесту нужны только его сценарии, без предзаливки.</summary>
    public void ClearScript()
    {
        lock (_sync) _script.Clear();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (_cts.IsCancellationRequested || !_listener.IsListening)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            var body = await new StreamReader(context.Request.InputStream, context.Request.ContentEncoding)
                .ReadToEndAsync(_cts.Token);

            var request = new ReceivedRequest(
                context.Request.HttpMethod,
                context.Request.Url?.AbsolutePath ?? "",
                context.Request.Headers.AllKeys
                    .Where(k => k != null)
                    .SelectMany(k => context.Request.Headers.GetValues(k!).Select(v => (Name: k!, Value: v)))
                    .ToArray(),
                body);

            Func<ReceivedRequest, Task<HttpResponseMessage>> responder;
            lock (_sync)
            {
                _requests.Add(request);
                responder = _script.Count > 0 ? _script.Dequeue() : _ => Task.FromResult(ErrorResponse());
            }

            var response = await responder(request);
            await WriteAsync(context, response);
        }
        catch (Exception)
        {
            // Клиент отключился (таймаут, отмена) — для fake это нормальный исход.
        }
    }

    private static async Task WriteAsync(HttpListenerContext context, HttpResponseMessage response)
    {
        try
        {
            context.Response.StatusCode = (int)response.StatusCode;
            foreach (var header in response.Headers)
            {
                foreach (var value in header.Value)
                {
                    if (!string.IsNullOrEmpty(header.Key))
                        context.Response.AppendHeader(header.Key, value);
                }
            }

            // HttpListener не выводит Content-Type автоматически — переносим заголовок из HttpResponseMessage.
            var contentType = response.Content?.Headers.ContentType?.ToString();
            if (contentType != null)
            {
                context.Response.ContentType = contentType;
            }

            var bytes = response.Content != null
                ? await response.Content.ReadAsByteArrayAsync()
                : Array.Empty<byte>();
            await context.Response.OutputStream.WriteAsync(bytes);
            context.Response.Close();
        }
        catch (Exception)
        {
            // Соединение уже закрыто клиентом — игнорируем.
        }
    }

    private static HttpResponseMessage ErrorResponse() =>
        new(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") };

    private static int GetFreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        _listener.Close();
        try { await _loop; } catch (Exception) { /* сервер остановлен */ }
        _cts.Dispose();
    }

    // ----- Управляемые ответы -----

    /// <summary>200 OK, application/json, валидный контракт: по фрейму на панель с N точками.</summary>
    public static HttpResponseMessage SuccessResponse(params (int PanelId, int Frames, int Points)[] panels)
    {
        var results = new Dictionary<string, object>();
        foreach (var (panelId, frames, points) in panels)
        {
            var frameList = new List<object>();
            for (var f = 0; f < frames; f++)
            {
                frameList.Add(new
                {
                    schema = new { fields = new[] { new { name = "time" }, new { name = "value" } } },
                    data = new
                    {
                        values = new object[]
                        {
                            Enumerable.Range(0, points).Select(i => 1000L + i).ToArray(),
                            Enumerable.Range(0, points).Select(i => (double)i).ToArray()
                        }
                    }
                });
            }

            results[$"p{panelId}"] = new { status = 200, frames = frameList };
        }

        return JsonResponse(new { results });
    }

    /// <summary>200 OK и правильный Content-Type, но 'frames' пустой — ошибочное содержимое при валидном контракте.</summary>
    public static HttpResponseMessage EmptyFramesResponse(params int[] panelIds) =>
        JsonResponse(new
        {
            results = panelIds.ToDictionary(
                id => $"p{id}",
                id => (object)new { status = 200, frames = Array.Empty<object>() })
        });

    /// <summary>Тело читаемо и валидно, но заголовок Content-Type нарушает контракт.</summary>
    public static HttpResponseMessage WrongContentTypeResponse(string body, string contentType = "text/html") =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, contentType) };

    public static HttpResponseMessage JsonResponse(object payload)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        return response;
    }

    public static HttpResponseMessage StatusResponse(HttpStatusCode status) =>
        new(status) { Content = new StringContent("{}") };
}

/// <summary>Запрос, записанный fake-сервисом: с него тесты проверяют, что дошёл именно наш вызов.</summary>
public sealed record ReceivedRequest(string Method, string Path, IReadOnlyList<(string Name, string Value)> Headers, string Body)
{
    public string? Header(string name) =>
        Headers.FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)).Value;
}
