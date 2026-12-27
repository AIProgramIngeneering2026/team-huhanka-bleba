using System.Text.Json;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Tools;

namespace GrafanaReports.Application;

/// <summary>Факт из ответа агента: поле контекста и его значение.</summary>
public sealed record AgentEvidenceFact(string Field, string Value);

/// <summary>Разобранный и проверенный ответ агента.</summary>
public sealed record AgentProposal(
    SuggestionAction Action,
    string Reason,
    IReadOnlyList<AgentEvidenceFact> Evidence,
    double Confidence);

/// <summary>Итог проверки ответа агента: либо предложение, либо причина отказа.</summary>
public sealed record AgentValidationOutcome(bool IsValid, AgentProposal? Proposal, string? RejectionReason);

/// <summary>
/// Проверка ответа mock-агента перед сохранением (практика 8.3):
///   - схема: допустимы только поля action, reason, evidence, confidence —
///     любое другое поле (например, попытка записать решение оператора или
///     изменить статус Job) отклоняет ответ целиком;
///   - action — из закрытого перечня;
///   - reason — непустое обоснование;
///   - evidence — минимум один факт, и каждое значение должно совпадать
///     со значением поля в переданном агенту контексте (выдуманные факты
///     и ссылки на неизвестные поля отклоняются);
///   - confidence — число в диапазоне [0, 1] включительно.
/// </summary>
public static class JobAnalysisValidator
{
    private static readonly string[] AllowedFields = ["action", "reason", "evidence", "confidence"];
    private static readonly string[] AllowedEvidenceFields = ["field", "value"];

    /// <summary>Закрытый перечень допустимых рекомендаций (имя в JSON → значение перечня).</summary>
    private static readonly Dictionary<string, SuggestionAction> AllowedActions = new(StringComparer.Ordinal)
    {
        ["check_delivery_status"] = SuggestionAction.CheckDeliveryStatus,
        ["retry_data_collection"] = SuggestionAction.RetryDataCollection,
        ["inspect_report"] = SuggestionAction.InspectReport,
        ["verify_metrics"] = SuggestionAction.VerifyMetrics,
        ["schedule_manual_review"] = SuggestionAction.ScheduleManualReview
    };

    public static AgentValidationOutcome Validate(string? json, JobAnalysisContext context)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Invalid("пустой ответ агента");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return Invalid("ответ агента не является корректным JSON");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return Invalid("корень ответа — не объект");

            // Белые списки полей: всё лишнее (decision, operator_comment, job_state, ...)
            // — попытка агента влиять на решение оператора или исход Job.
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!AllowedFields.Contains(property.Name, StringComparer.Ordinal))
                    return Invalid($"недопустимое поле ответа: '{property.Name}'");
            }

            if (!document.RootElement.TryGetProperty("action", out var actionElement)
                || actionElement.ValueKind != JsonValueKind.String)
                return Invalid("поле 'action' отсутствует или не строка");
            if (!AllowedActions.TryGetValue(actionElement.GetString()!, out var action))
                return Invalid($"действие '{actionElement.GetString()}' вне закрытого перечня");

            if (!document.RootElement.TryGetProperty("reason", out var reasonElement)
                || reasonElement.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(reasonElement.GetString()))
                return Invalid("обоснование 'reason' отсутствует или пустое");

            if (!document.RootElement.TryGetProperty("evidence", out var evidenceElement)
                || evidenceElement.ValueKind != JsonValueKind.Array
                || evidenceElement.GetArrayLength() == 0)
                return Invalid("в 'evidence' должен быть хотя бы один факт");

            var facts = context.ToFactDictionary();
            var parsedEvidence = new List<AgentEvidenceFact>();
            foreach (var item in evidenceElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    return Invalid("факт 'evidence' — не объект");
                foreach (var property in item.EnumerateObject())
                {
                    if (!AllowedEvidenceFields.Contains(property.Name, StringComparer.Ordinal))
                        return Invalid($"недопустимое поле факта: '{property.Name}'");
                }

                if (!item.TryGetProperty("field", out var fieldElement)
                    || fieldElement.ValueKind != JsonValueKind.String
                    || !item.TryGetProperty("value", out var valueElement)
                    || valueElement.ValueKind != JsonValueKind.String)
                    return Invalid("факт должен содержать строковые 'field' и 'value'");

                var field = fieldElement.GetString()!;
                var value = valueElement.GetString()!;
                if (!facts.TryGetValue(field, out var expected))
                    return Invalid($"факт ссылается на неизвестное поле контекста: '{field}'");
                if (!string.Equals(value, expected, StringComparison.Ordinal))
                    return Invalid($"факт '{field}' не совпадает с переданными данными");

                parsedEvidence.Add(new AgentEvidenceFact(field, value));
            }

            if (!document.RootElement.TryGetProperty("confidence", out var confidenceElement)
                || confidenceElement.ValueKind != JsonValueKind.Number
                || !confidenceElement.TryGetDouble(out var confidence)
                || double.IsNaN(confidence) || double.IsInfinity(confidence)
                || confidence < 0.0 || confidence > 1.0)
                return Invalid("'confidence' должно быть числом в диапазоне [0, 1]");

            return new AgentValidationOutcome(
                true,
                new AgentProposal(action, reasonElement.GetString()!, parsedEvidence, confidence),
                null);
        }
    }

    /// <summary>Канонический JSON фактов для сохранения в предложении.</summary>
    public static string SerializeEvidence(IReadOnlyList<AgentEvidenceFact> evidence) =>
        JsonSerializer.Serialize(evidence.Select(fact => new { field = fact.Field, value = fact.Value }));

    private static AgentValidationOutcome Invalid(string reason) =>
        new(false, null, reason);
}