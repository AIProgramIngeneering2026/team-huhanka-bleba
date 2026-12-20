using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GrafanaReports.API.Dtos;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Observability;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Repository;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrafanaReports.API.Controllers;

/// <summary>
/// Контроллер для управления Job (задачами) жизненного цикла отчётов.
/// API является тонким слоем — логика переходов состояния инкапсулирована внутри объекта Job.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "ViewerOrAdministrator")]
public class JobController : ControllerBase
{
    private readonly IJobRepository _jobRepository;
    private readonly IIdempotencyRepository _idempotencyRepository;
    private readonly ICorrelationContext _correlation;
    private readonly ILogger<JobController> _logger;

    /// <summary>
    /// Конструктор контроллера.
    /// </summary>
    public JobController(
        IJobRepository jobRepository,
        IIdempotencyRepository idempotencyRepository,
        ICorrelationContext correlation,
        ILogger<JobController> logger)
    {
        _jobRepository = jobRepository;
        _idempotencyRepository = idempotencyRepository;
        _correlation = correlation;
        _logger = logger;
    }

    /// <summary>
    /// Получает идентификатор текущего пользователя из JWT токена.
    /// </summary>
    private Guid GetCurrentUserId()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier);
        return userIdClaim != null ? Guid.Parse(userIdClaim.Value) : Guid.Empty;
    }

    /// <summary>
    /// Получает роль текущего пользователя из JWT токена.
    /// </summary>
    private Role GetCurrentRole()
    {
        var roleClaim = User.FindFirst(ClaimTypes.Role);
        return roleClaim != null && Enum.TryParse(roleClaim.Value, out Role role) ? role : Role.Viewer;
    }

    /// <summary>
    /// Создаёт новый Job в состоянии Scheduled.
    /// Поддерживает идемпотентность через заголовок Idempotency-Key.
    /// </summary>
    /// <param name="request">Данные для создания Job.</param>
    /// <returns>Созданный Job с его идентификатором и начальным состоянием, либо кэшированный ответ при совпадении ключа и тела.</returns>
    [HttpPost]
    [Authorize(Policy = "AdministratorOnly")]
    [ProducesResponseType(typeof(JobResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(JobResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateJob([FromBody] CreateJobRequest request)
    {
        var idempotencyKey = HttpContext.Request.Headers["Idempotency-Key"].ToString();

        // Вычисляем хеш тела запроса для сравнения
        var requestBodyHash = ComputeSha256Hash(request);

        IdempotencyKey? existingRecord;
        if (!string.IsNullOrEmpty(idempotencyKey))
        {
            existingRecord = await _idempotencyRepository.FindByKeyAsync(idempotencyKey);

            if (existingRecord != null)
            {
                // Ключ уже существует — проверяем совпадение тела
                if (!existingRecord.RequestBodyHash.SequenceEqual(requestBodyHash))
                {
                    return Conflict(new ProblemDetails
                    {
                        Status = StatusCodes.Status409Conflict,
                        Title = "Idempotency key conflict",
                        Detail = $"Idempotency key '{idempotencyKey}' already exists with a different request body."
                    });
                }

                // Ключ и тело совпадают — возвращаем кэшированный ответ без создания нового Job
                if (existingRecord.JobId is null)
                    return StatusCode(StatusCodes.Status500InternalServerError, new ProblemDetails { Title = "Internal error: missing job reference" });

                var existingJob = await _jobRepository.GetByIdAsync(existingRecord.JobId.Value);
                return Ok(MapToResponse(existingJob!));
            }
        }
        else
        {
            // Если ключ не передан, продолжаем обычное создание без проверки идемпотентности
            existingRecord = null;
        }

        var job = new Job();
        job.OwnerId = GetCurrentUserId();
        job.UpdateStrategy(JobStrategy.CreateReportDefault());
        // Correlation ID запроса создания сохраняется вместе с Job:
        // фоновые события выполнения ссылаются на него, чтобы их можно было связать.
        job.CreatedCorrelationId = _correlation.CorrelationId;
        await _jobRepository.AddAsync(job);
        _logger.JobCreated(job.Id, job.CreatedCorrelationId);

        // Сохраняем запись для последующей идемпотентности
        if (!string.IsNullOrEmpty(idempotencyKey))
        {
            var idempotencyRecord = new IdempotencyKey
            {
                Key = idempotencyKey,
                RequestBodyHash = requestBodyHash,
                JobId = job.Id,
                StatusCode = StatusCodes.Status201Created
            };
            await _idempotencyRepository.CreateAsync(idempotencyRecord);
        }

        return CreatedAtAction(
            nameof(GetJob),
            new { jobId = job.Id },
            MapToResponse(job));
    }

    /// <summary>
    /// Получает детальную информацию о Job по его идентификатору.
    /// Доступ имеют: владелец задания и администраторы.
    /// </summary>
    /// <param name="jobId">Идентификатор Job.</param>
    /// <returns>Детальная информация о Job, включая текущее состояние и разрешённые переходы.</returns>
    [HttpGet("{jobId:guid}")]
    [ProducesResponseType(typeof(JobResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetJob(Guid jobId)
    {
        var job = await _jobRepository.GetByIdAsync(jobId);

        if (job is null)
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Job not found",
                Detail = $"Job with id '{jobId}' was not found."
            });

        var currentUserId = GetCurrentUserId();
        var currentRole = GetCurrentRole();
        if (!job.HasAccess(currentUserId, currentRole))
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Access denied",
                Detail = $"User '{currentUserId}' does not have access to this job."
            });

        // Событие чтения состояния: у этого запроса свой correlation ID,
        // а job_id связывает запись с событиями создания и фонового выполнения.
        _logger.JobStateRead(jobId, _correlation.CorrelationId);

        return Ok(MapToResponse(job));
    }

    /// <summary>
    /// Получает список всех активных (не завершённых) Job.
    /// Лимит: не более 1000 записей одним запросом.
    /// Для обычных пользователей — только их собственные задания.
    /// </summary>
    /// <returns>Список активных Job (до 1000).</returns>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<JobResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetActiveJobs()
    {
        var jobs = await _jobRepository.GetActiveJobsAsync();

        // Фильтрация по доступу: админы видят все, остальные — только свои
        var currentUserId = GetCurrentUserId();
        var currentRole = GetCurrentRole();
        if (currentRole != Role.Administrator)
        {
            jobs = jobs.Where(j => j.OwnerId == currentUserId);
        }

        return Ok(jobs.Take(1000).Select(MapToResponse));
    }

    /// <summary>
    /// Преобразует Job в DTO для API-ответа.
    /// </summary>
    private static JobResponse MapToResponse(Job job) => new()
    {
        Id = job.Id,
        State = job.State,
    };

    /// <summary>
    /// Вычисляет SHA256 хеш объекта (используется для сравнения тела запроса).
    /// </summary>
    private static byte[] ComputeSha256Hash(object value)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(value);
        return SHA256.HashData(Encoding.UTF8.GetBytes(json));
    }
}
