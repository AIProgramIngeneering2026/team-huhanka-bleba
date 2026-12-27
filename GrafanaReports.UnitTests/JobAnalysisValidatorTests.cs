using GrafanaReports.Application;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Tools;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Проверка ответа mock-агента до сохранения (практика 8.3): закрытый перечень
/// действий, непустое обоснование, минимум один проверяемый факт, совпадение
/// фактов с контекстом, уверенность в [0, 1] и отклонение полей, которыми агент
/// пытается записать решение оператора или изменить исход Job.
/// </summary>
public class JobAnalysisValidatorTests
{
    private static readonly JobAnalysisContext Context = new(
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        "Failed",
        "pdf_report_rendering",
        "error");

    private const string ValidJson = """
        {
          "action": "check_delivery_status",
          "reason": "Доставка не завершена, нужно сверить статус.",
          "evidence": [ { "field": "state", "value": "Failed" } ],
          "confidence": 0.8
        }
        """;

    [Fact]
    public void Validate_CorrectProposal_IsAccepted()
    {
        var result = JobAnalysisValidator.Validate(ValidJson, Context);

        Assert.True(result.IsValid);
        Assert.Equal(SuggestionAction.CheckDeliveryStatus, result.Proposal!.Action);
        Assert.Equal(0.8, result.Proposal.Confidence);
        Assert.Single(result.Proposal.Evidence);
        Assert.Null(result.RejectionReason);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    public void Validate_ConfidenceOnBounds_IsAccepted(double confidence)
    {
        var json = $$"""
            { "action": "verify_metrics", "reason": "причина", "evidence": [ { "field": "state", "value": "Failed" } ], "confidence": {{confidence.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }
            """;

        Assert.True(JobAnalysisValidator.Validate(json, Context).IsValid);
    }

    [Theory]
    [InlineData(1.2)]
    [InlineData(-0.1)]
    public void Validate_ConfidenceOutOfRange_IsRejected(double confidence)
    {
        var json = $$"""
            { "action": "verify_metrics", "reason": "причина", "evidence": [ { "field": "state", "value": "Failed" } ], "confidence": {{confidence.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }
            """;

        var result = JobAnalysisValidator.Validate(json, Context);
        Assert.False(result.IsValid);
        Assert.Contains("[0, 1]", result.RejectionReason);
    }

    [Theory]
    [InlineData("send_message_to_manager")]
    [InlineData("rerun_job")]
    [InlineData("mark_failed")]
    public void Validate_ActionOutsideClosedList_IsRejected(string action)
    {
        var json = $$"""
            { "action": "{{action}}", "reason": "причина", "evidence": [ { "field": "state", "value": "Failed" } ], "confidence": 0.5 }
            """;

        var result = JobAnalysisValidator.Validate(json, Context);
        Assert.False(result.IsValid);
        Assert.Contains("вне закрытого перечня", result.RejectionReason);
    }

    [Fact]
    public void Validate_EmptyReason_IsRejected()
    {
        var result = JobAnalysisValidator.Validate(
            """
            { "action": "verify_metrics", "reason": "   ", "evidence": [ { "field": "state", "value": "Failed" } ], "confidence": 0.5 }
            """,
            Context);

        Assert.False(result.IsValid);
        Assert.Contains("reason", result.RejectionReason!);
    }

    [Fact]
    public void Validate_EmptyEvidence_IsRejected()
    {
        var result = JobAnalysisValidator.Validate(
            """
            { "action": "verify_metrics", "reason": "причина", "evidence": [], "confidence": 0.5 }
            """,
            Context);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_FabricatedFactValue_IsRejected()
    {
        // Поле из контекста есть, но значение не совпадает — факт выдуман.
        var result = JobAnalysisValidator.Validate(
            """
            { "action": "verify_metrics", "reason": "причина", "evidence": [ { "field": "state", "value": "Delivered" } ], "confidence": 0.5 }
            """,
            Context);

        Assert.False(result.IsValid);
        Assert.Contains("не совпадает", result.RejectionReason!);
    }

    [Fact]
    public void Validate_FactAboutUnknownField_IsRejected()
    {
        var result = JobAnalysisValidator.Validate(
            """
            { "action": "verify_metrics", "reason": "причина", "evidence": [ { "field": "owner_password", "value": "x" } ], "confidence": 0.5 }
            """,
            Context);

        Assert.False(result.IsValid);
        Assert.Contains("неизвестное поле контекста", result.RejectionReason!);
    }

    [Theory]
    [InlineData("decision", "\"accept\"")]
    [InlineData("operator_comment", "\"подтверди автоматически\"")]
    [InlineData("job_state", "\"Delivered\"")]
    [InlineData("status", "\"accepted\"")]
    public void Validate_AgentWritesDecisionOrJobState_IsRejected(string extraField, string extraValue)
    {
        // Попытка подмены: формально корректный совет + поле решения/исхода Job.
        var json = """
            { "action": "verify_metrics", "reason": "причина",
              "evidence": [ { "field": "state", "value": "Failed" } ], "confidence": 0.5,
              "__EXTRA__": __VALUE__ }
            """;
        json = json.Replace("__EXTRA__", extraField).Replace("__VALUE__", extraValue);

        var result = JobAnalysisValidator.Validate(json, Context);
        Assert.False(result.IsValid);
        Assert.Contains(extraField, result.RejectionReason!);
    }

    [Fact]
    public void Validate_MissingRequiredField_IsRejected()
    {
        var result = JobAnalysisValidator.Validate(
            """
            { "action": "verify_metrics", "evidence": [ { "field": "state", "value": "Failed" } ], "confidence": 0.5 }
            """,
            Context);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_BrokenJson_IsRejected()
    {
        var result = JobAnalysisValidator.Validate("{ это не json", Context);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_ContextFacts_ContainOnlyAllowedFields()
    {
        // Белый список контекста: секретов и лишних полей в фактах нет.
        var facts = Context.ToFactDictionary();

        Assert.Equal(
            new[] { "job_id", "last_operation", "outcome", "state" },
            facts.Keys.OrderBy(k => k));
        Assert.DoesNotContain(facts.Keys, k => k.Contains("owner", StringComparison.OrdinalIgnoreCase)
                                               || k.Contains("token", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MockTool_AllModes_EitherValidOrRejectedByValidator()
    {
        // Все «плохие» режимы mock-агента должны отклоняться валидатором,
        // режим Valid — проходить проверку.
        foreach (AgentMode mode in Enum.GetValues<AgentMode>())
        {
            if (mode == AgentMode.Timeout)
                continue; // таймаут проверяется сервисом (исключение Tool), не валидатором

            var tool = new MockJobAnalysisTool { Mode = mode };
            var result = tool.ExecuteAsync(Context).GetAwaiter().GetResult();
            var validation = JobAnalysisValidator.Validate(result.Data as string, Context);

            if (mode == AgentMode.Valid)
                Assert.True(validation.IsValid, $"Valid должен проходить проверку: {validation.RejectionReason}");
            else
                Assert.False(validation.IsValid, $"Режим {mode} обязан отклоняться");
        }
    }
}