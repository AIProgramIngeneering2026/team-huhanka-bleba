namespace GrafanaReports.Domain.Enums;

/// <summary>
/// Закрытый перечень рекомендаций, которые агент может предложить оператору
/// по завершённой Job отчёта. Значения вне перечня ответ агента не проходит
/// (см. JobAnalysisValidator в Application). Рекомендация ничего не выполняет:
/// сервис не перезапускает Job и не меняет его исход.
/// </summary>
public enum SuggestionAction
{
    /// <summary>Сверить статус доставки у провайдера перед повторной отправкой.</summary>
    CheckDeliveryStatus,

    /// <summary>Проверить источники данных (дашборды/панели Grafana) перед повтором сбора.</summary>
    RetryDataCollection,

    /// <summary>Разобрать содержимое отчёта вручную (нужен человек, автоматика не поможет).</summary>
    InspectReport,

    /// <summary>Сверить метрики и журнал выполнения операции.</summary>
    VerifyMetrics,

    /// <summary>Выборочный ручной контроль после успешной доставки.</summary>
    ScheduleManualReview
}