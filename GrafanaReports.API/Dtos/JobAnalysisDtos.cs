using System.ComponentModel.DataAnnotations;

namespace GrafanaReports.API.Dtos;

/// <summary>Факт из ответа агента: поле контекста и его значение.</summary>
public class EvidenceFactDto
{
    public string Field { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

/// <summary>Предложение следующего шага, сформированное агентом по завершённой Job.</summary>
public class SuggestionResponse
{
    public Guid Id { get; set; }
    public Guid JobId { get; set; }
    public int AttemptNumber { get; set; }

    /// <summary>Рекомендация из закрытого перечня (check_delivery_status и другие).</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Обоснование агента.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Проверенные факты, на которых основан совет.</summary>
    public IReadOnlyList<EvidenceFactDto> Evidence { get; set; } = [];

    /// <summary>Уверенность агента, [0, 1]. Решение всегда принимает человек.</summary>
    public double Confidence { get; set; }

    /// <summary>awaiting_decision / accepted / rejected.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Момент сохранения предложения (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>Correlation ID запроса, вызвавшего анализ.</summary>
    public string? CorrelationId { get; set; }
}

/// <summary>Решение оператора по предложению (хранится отдельно от ответа агента).</summary>
public class DecisionResponse
{
    public Guid Id { get; set; }
    public Guid SuggestionId { get; set; }

    /// <summary>accept / reject.</summary>
    public string Decision { get; set; } = string.Empty;

    /// <summary>Краткое объяснение выбора оператора.</summary>
    public string Comment { get; set; } = string.Empty;

    /// <summary>Серверное время решения (UTC).</summary>
    public DateTime DecidedAt { get; set; }

    public Guid DecidedByUserId { get; set; }
}

/// <summary>Предложение и решение по Job (решение null, пока не записано).</summary>
public class AnalysisResponse
{
    public SuggestionResponse? Suggestion { get; set; }
    public DecisionResponse? Decision { get; set; }
}

/// <summary>Запрос решения оператора. Комментарий обязателен и непустой.</summary>
public class DecideSuggestionRequest
{
    [Required]
    public Guid SuggestionId { get; set; }

    /// <summary>accept или reject.</summary>
    [Required]
    public string Decision { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [StringLength(1000, MinimumLength = 1)]
    public string Comment { get; set; } = string.Empty;
}