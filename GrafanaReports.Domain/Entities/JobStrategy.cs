using GrafanaReports.Domain.Enums;

namespace GrafanaReports.Domain.Entities;

public class JobStrategy
{
    public (State ExecutingState, string ExecutingOperationName)[] Stages { get; init; } = [];

    /// <summary>
    /// Стратегия отчёта по умолчанию: сбор данных → агрегация → PDF → доставка.
    /// Первая стадия — исходное состояние, её операция не выполняется.
    /// </summary>
    public static JobStrategy CreateReportDefault() => new()
    {
        Stages =
        [
            (State.Scheduled, "scheduled"),
            (State.Collecting, "grafana_data_collecting"),
            (State.Aggregating, "point_data_aggregating"),
            (State.Rendering, "pdf_report_rendering"),
            (State.Delivering, "report_delivering"),
            (State.Delivered, "delivered")
        ]
    };

    public (State ExecutingState, string ExecutingOperationName) GetStageByOperationName(string operationName) =>
        Stages.First(x => x.ExecutingOperationName == operationName);

    public (State ExecutingState, string ExecutingOperationName) GetStageAfterOperationName(string operationName)
    {
        var index = Array.IndexOf(Stages, GetStageByOperationName(operationName)) + 1;
        return index < Stages.Length ? Stages[index] : throw new ArgumentOutOfRangeException();
    }
}