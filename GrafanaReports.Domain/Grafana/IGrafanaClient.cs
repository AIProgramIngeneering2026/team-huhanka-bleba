namespace GrafanaReports.Domain.Grafana;

/// <summary>
/// Запрос данных панелей дашборда за период (вход операции grafana_data_collecting).
/// </summary>
/// <param name="DashboardUid">uid дашборда Grafana.</param>
/// <param name="PanelIds">id панелей, данные которых собираем.</param>
/// <param name="From">начало периода.</param>
/// <param name="To">конец периода.</param>
public sealed record GrafanaPanelQuery(string DashboardUid, IReadOnlyList<int> PanelIds, DateTimeOffset From, DateTimeOffset To);

/// <summary>
/// Данные одной панели: сколько фреймов вернула Grafana и сколько точек в них.
/// </summary>
public sealed record GrafanaPanelData(int PanelId, int Frames, int Points);

/// <summary>
/// Результат запроса: данные по каждой запрошенной панели в том же порядке.
/// </summary>
public sealed record GrafanaQueryResult(IReadOnlyList<GrafanaPanelData> Panels)
{
    public int TotalPoints => Panels.Sum(p => p.Points);
}

/// <summary>
/// Порт внешней интеграции: чтение данных панелей из Grafana HTTP API (POST /api/ds/query).
/// Адаптер отвечает за контракт ответа (статус, заголовок Content-Type, структура JSON)
/// и за таймауты с повторами. Реализация — GrafanaReports.Infrastructure.
/// При сбое бросает GrafanaApiException с кодом по контракту, успехом считается только
/// ответ со статусом 200, JSON-контрактом и непустыми данными всех запрошенных панелей.
/// </summary>
public interface IGrafanaClient
{
    Task<GrafanaQueryResult> QueryPanelDataAsync(GrafanaPanelQuery query, CancellationToken cancellationToken = default);
}
