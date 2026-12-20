using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Grafana;

namespace GrafanaReports.Domain.Tools;

/// <summary>
/// Параметры операции сбора данных панелей (часть контракта grafana.collect, docs/tool-contract.md).
/// </summary>
public sealed record GrafanaCollectParameters(string DashboardUid, int[] PanelIds, DateTimeOffset From, DateTimeOffset To);

/// <summary>
/// Сбор данных панелей Grafana. Внешняя операция идёт через порт IGrafanaClient:
/// успехом считается только валидный ответ Grafana (контракт + содержимое),
/// иначе Tool возвращает ToolResult.Fail с кодом отказа — Job не считается выполненной.
/// Повторяемый (IRetryableTool): временные сбои Grafana переживает на уровне Dispatcher.
/// </summary>
public class GrafanaDataCollectingTool : Tool, IRetryableTool
{
    private readonly IGrafanaClient _client;

    public GrafanaDataCollectingTool(IGrafanaClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public override string OperationName { get; } = "grafana_data_collecting";

    protected override ToolValidationResult ValidateParameters(object? parameters)
    {
        if (parameters is not GrafanaCollectParameters p)
        {
            return ToolValidationResult.Fail("parameters", "ожидались параметры сбора данных Grafana");
        }

        if (string.IsNullOrWhiteSpace(p.DashboardUid))
        {
            return ToolValidationResult.Fail(nameof(p.DashboardUid), "пустой uid дашборда");
        }

        if (p.PanelIds.Length == 0)
        {
            return ToolValidationResult.Fail(nameof(p.PanelIds), "не запрошено ни одной панели");
        }

        if (p.From >= p.To)
        {
            return ToolValidationResult.Fail(nameof(p.From), "период пустой или перевёрнут");
        }

        return ToolValidationResult.Success();
    }

    protected override async Task<ToolResult> ExecuteCoreAsync(object? parameters, CancellationToken cancellationToken = default)
    {
        var p = (GrafanaCollectParameters)parameters;
        var query = new GrafanaPanelQuery(p.DashboardUid, p.PanelIds, p.From, p.To);

        try
        {
            var data = await _client.QueryPanelDataAsync(query, cancellationToken);
            return ToolResult.Ok(data);
        }
        catch (GrafanaApiException ex)
        {
            // Отказ внешней системы — предсказуемая ошибка операции с кодом по контракту,
            // без секретов (токены и подписанные URL адаптер в сообщение не кладёт).
            return ToolResult.Fail($"[{ex.Code}] {ex.Message}", ex.Code);
        }
    }
}
