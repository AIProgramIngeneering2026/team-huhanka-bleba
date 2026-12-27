using System.Security.Claims;
using System.Text;
using System.Text.Json;
using GrafanaReports.API.Dtos;
using GrafanaReports.Application;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Exceptions;
using GrafanaReports.Domain.Observability;
using GrafanaReports.Domain.Repository;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrafanaReports.API.Controllers;

/// <summary>
/// Сценарий «агент предлагает — оператор решает» (практика 8) для завершённых Job:
///   POST /api/job/{jobId}/analysis           — запросить анализ результата;
///   GET  /api/job/{jobId}/analysis           — прочитать предложение и решение;
///   POST /api/job/{jobId}/analysis/decision  — записать решение оператора.
/// Обычное чтение Job (GET /api/job/{jobId}) анализ не запускает.
/// Сервис не выполняет предложенное действие и не меняет исход Job.
/// Доступ: анализ и чтение — владелец Job или администратор (как у JobController);
/// запись решения — только администратор (изменение данных, политика AdministratorOnly).
/// </summary>
[ApiController]
[Route("api/job/{jobId:guid}/analysis")]
[Authorize(Policy = "ViewerOrAdministrator")]
public class JobAnalysisController : ControllerBase
{
    private static readonly JsonSerializerOptions EvidenceJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IJobRepository _jobRepository;
    private readonly JobAnalysisService _analysisService;
    private readonly ICorrelationContext _correlation;
    private readonly ILogger<JobAnalysisController> _logger;

    public JobAnalysisController(
        IJobRepository jobRepository,
        JobAnalysisService analysisService,
        ICorrelationContext correlation,
        ILogger<JobAnalysisController> logger)
    {
        _jobRepository = jobRepository;
        _analysisService = analysisService;
        _correlation = correlation;
        _logger = logger;
    }

    private Guid GetCurrentUserId()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier);
        return userIdClaim != null ? Guid.Parse(userIdClaim.Value) : Guid.Empty;
    }

    private Role GetCurrentRole()
    {
        var roleClaim = User.FindFirst(ClaimTypes.Role);
        return roleClaim != null && Enum.TryParse(roleClaim.Value, out Role role) ? role : Role.Viewer;
    }

    /// <summary>
    /// Запрашивает анализ завершённой Job. До вызова агента проверяет существование
    /// Job, доступ и терминальное состояние. Для одной Job возвращается одно
    /// предложение: повторный запрос отдаёт сохранённое (тот же ID и содержание).
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(SuggestionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(SuggestionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RequestAnalysis(
        Guid jobId, CancellationToken cancellationToken)
    {
        var accessError = await CheckJobAccessAsync(jobId);
        if (accessError is not null)
            return accessError;

        try
        {
            var (suggestion, created) = await _analysisService.RequestAnalysisAsync(jobId, cancellationToken);
            var response = MapSuggestion(suggestion, null);
            if (!created)
                return Ok(response);

            return CreatedAtAction(nameof(GetAnalysis), new { jobId }, response);
        }
        catch (JobAnalysisException ex)
        {
            return MapAnalysisError(jobId, ex);
        }
    }

    /// <summary>
    /// Читает предложение и решение по Job (в том числе после перезапуска приложения).
    /// 404, если анализ ещё не запрашивался.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(AnalysisResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAnalysis(Guid jobId, CancellationToken cancellationToken)
    {
        var accessError = await CheckJobAccessAsync(jobId);
        if (accessError is not null)
            return accessError;

        var (suggestion, decision) = await _analysisService.GetAnalysisAsync(jobId, cancellationToken);
        if (suggestion is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Suggestion not found",
                Detail = $"Для Job '{jobId}' предложение агента ещё не сформировано."
            });
        }

        _logger.JobStateRead(jobId, _correlation.CorrelationId);
        return Ok(new AnalysisResponse
        {
            Suggestion = MapSuggestion(suggestion, decision),
            Decision = decision is null ? null : MapDecision(decision)
        });
    }

    /// <summary>
    /// Записывает окончательное решение оператора (принять/отклонить) с обязательным
    /// комментарием. Повтор того же запроса возвращает сохранённые данные с прежним
    /// временем; изменение выбора или комментария — конфликт 409.
    /// Выполнять предложенное действие сервис не будет.
    /// </summary>
    [HttpPost("decision")]
    [Authorize(Policy = "AdministratorOnly")]
    [ProducesResponseType(typeof(DecisionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(DecisionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Decide(
        Guid jobId, [FromBody] DecideSuggestionRequest request, CancellationToken cancellationToken)
    {
        var accessError = await CheckJobAccessAsync(jobId);
        if (accessError is not null)
            return accessError;

        if (!Enum.TryParse<SuggestionDecisionType>(request.Decision, ignoreCase: true, out var decision))
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid decision",
                Detail = "Поле 'decision' должно быть 'accept' или 'reject'."
            });
        }

        try
        {
            var (saved, created) = await _analysisService.DecideAsync(
                jobId, request.SuggestionId, decision, request.Comment, GetCurrentUserId(), cancellationToken);
            if (!created)
                return Ok(MapDecision(saved));

            return StatusCode(StatusCodes.Status201Created, MapDecision(saved));
        }
        catch (JobAnalysisException ex)
        {
            return MapAnalysisError(jobId, ex);
        }
    }

    /// <summary>Проверяет существование Job и доступ текущего пользователя (владелец или администратор).</summary>
    private async Task<IActionResult?> CheckJobAccessAsync(Guid jobId)
    {
        var job = await _jobRepository.GetByIdAsync(jobId);
        if (job is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Job not found",
                Detail = $"Job with id '{jobId}' was not found."
            });
        }

        if (!job.HasAccess(GetCurrentUserId(), GetCurrentRole()))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Access denied",
                Detail = $"User '{GetCurrentUserId()}' does not have access to this job."
            });
        }

        return null;
    }

    /// <summary>Маппинг кодов ошибки анализа в HTTP-статусы (единый формат ProblemDetails).</summary>
    private IActionResult MapAnalysisError(Guid jobId, JobAnalysisException ex)
    {
        var details = new ProblemDetails { Detail = ex.Message };
        return ex.ErrorCode switch
        {
            "job_not_found" or "suggestion_not_found" => NotFound(WithStatus(details, 404, ex.ErrorCode)),
            "job_not_completed" or "decision_conflict" => Conflict(WithStatus(details, 409, ex.ErrorCode)),
            "invalid_comment" => BadRequest(WithStatus(details, 400, ex.ErrorCode)),
            "agent_timeout" => StatusCode(StatusCodes.Status504GatewayTimeout, WithStatus(details, 504, ex.ErrorCode)),
            _ => StatusCode(StatusCodes.Status502BadGateway, WithStatus(details, 502, ex.ErrorCode))
        };
    }

    private static ProblemDetails WithStatus(ProblemDetails details, int status, string errorCode)
    {
        details.Status = status;
        details.Title = errorCode;
        details.Extensions["errorCode"] = errorCode;
        return details;
    }

    private static SuggestionResponse MapSuggestion(
        Domain.Entities.JobSuggestion suggestion, Domain.Entities.JobSuggestionDecision? decision)
    {
        var status = decision is null
            ? suggestion.Status.ToString()
            : (decision.Decision == SuggestionDecisionType.Accept
                ? SuggestionStatus.Accepted.ToString()
                : SuggestionStatus.Rejected.ToString());

        return new SuggestionResponse
        {
            Id = suggestion.Id,
            JobId = suggestion.JobId,
            AttemptNumber = suggestion.AttemptNumber,
            Action = ToSnakeCase(suggestion.Action.ToString()),
            Reason = suggestion.Reason,
            Evidence = JsonSerializer.Deserialize<List<EvidenceFactDto>>(suggestion.EvidenceJson, EvidenceJsonOptions)
                       ?? [],
            Confidence = suggestion.Confidence,
            Status = status,
            CreatedAt = suggestion.CreatedAt,
            CorrelationId = suggestion.CreatedCorrelationId
        };
    }

    private static DecisionResponse MapDecision(Domain.Entities.JobSuggestionDecision decision) => new()
    {
        Id = decision.Id,
        SuggestionId = decision.SuggestionId,
        Decision = decision.Decision.ToString().ToLowerInvariant(),
        Comment = decision.Comment,
        DecidedAt = decision.DecidedAt,
        DecidedByUserId = decision.DecidedByUserId
    };

    /// <summary>ScheduleManualReview → schedule_manual_review: имена действий в JSON — snake_case.</summary>
    private static string ToSnakeCase(string value)
    {
        var builder = new StringBuilder(value.Length + 4);
        foreach (var c in value)
        {
            if (char.IsUpper(c) && builder.Length > 0)
                builder.Append('_');
            builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString();
    }
}