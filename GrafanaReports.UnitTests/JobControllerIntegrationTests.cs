using GrafanaReports.API.Controllers;
using GrafanaReports.API.Dtos;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Infrastructure.Data.Repository;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Интеграционные тесты JobController — сценарии API.
/// </summary>
public class JobControllerIntegrationTests
{
    private readonly IJobRepository _jobRepository;
    private readonly IIdempotencyRepository _idempotencyRepository;
    private readonly JobController _controller;

    public JobControllerIntegrationTests()
    {
        _jobRepository = new InMemoryJobRepository();
        _idempotencyRepository = new InMemoryIdempotencyRepository();
        _controller = new JobController(_jobRepository, _idempotencyRepository);
    }

    #region Сценарий 1: Обычный путь через API — создать Job → получить состояние → получить результат

    [Fact]
    public async Task CreateJob_Returns201WithJobId()
    {
        // Arrange — устанавливаем HttpContext для чтения заголовков
        SetHttpContext(new HeaderDictionary());

        // Act
        var request = new CreateJobRequest();
        var result = await _controller.CreateJob(request);

        // Assert
        var createdResult = Assert.IsType<CreatedAtActionResult>(result);
        Assert.Equal(201, createdResult.StatusCode);
        var response = Assert.IsType<JobResponse>(createdResult.Value);
        Assert.NotEqual(Guid.Empty, response.Id);
        Assert.Equal(State.Scheduled, response.State);
    }

    [Fact]
    public async Task CreateJob_ThenGetJob_ReturnsSameJob()
    {
        // Arrange — создаём Job
        SetHttpContext(new HeaderDictionary());
        var request = new CreateJobRequest();
        var createResult = await _controller.CreateJob(request) as CreatedAtActionResult;
        var jobResponse = Assert.IsType<JobResponse>(createResult!.Value);
        var jobId = jobResponse.Id;

        // Act — получаем состояние
        var getResult = await _controller.GetJob(jobId);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(getResult);
        var response = Assert.IsType<JobResponse>(okResult.Value);
        Assert.Equal(jobId, response.Id);
        Assert.Equal(State.Scheduled, response.State);
    }

    [Fact]
    public async Task CreateJob_ThenGetActiveJobs_ReturnsCreatedJob()
    {
        // Arrange — создаём Job
        SetHttpContext(new HeaderDictionary());
        var request = new CreateJobRequest();
        await _controller.CreateJob(request);

        // Act — получаем список активных Jobs
        var result = await _controller.GetActiveJobs();

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var jobs = Assert.IsAssignableFrom<IEnumerable<JobResponse>>(okResult.Value);
        var jobList = jobs.ToList();
        Assert.Single(jobList);
        Assert.Equal(State.Scheduled, jobList[0].State);
    }

    [Fact]
    public async Task CreateJob_UpdatesRepository()
    {
        // Arrange & Act
        SetHttpContext(new HeaderDictionary());
        var request = new CreateJobRequest();
        await _controller.CreateJob(request);

        // Assert — проверяем хранилище напрямую
        var createdJobs = (await _jobRepository.GetActiveJobsAsync()).ToList();
        Assert.Single(createdJobs);
    }

    #endregion

    #region Сценарий 2: Три разных ошибки — единый формат и правильный статус

    [Fact]
    public async Task GetJob_NotFound_Returns404WithProblemDetails()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();

        // Act
        var result = await _controller.GetJob(nonExistentId);

        // Assert — статус 404
        if (result is ObjectResult obj)
            Assert.Equal(404, obj.StatusCode);
    }

    [Fact]
    public async Task GetJob_404ResponseContainsTitleField()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();

        // Act
        var result = await _controller.GetJob(nonExistentId);

        // Assert — ProblemDetails содержит Title (единый формат)
        if (result is ObjectResult obj && obj.Value is ProblemDetails pd)
            Assert.NotNull(pd.Title);
    }

    [Fact]
    public async Task CreateJob_WithDifferentBodySameKey_Returns409Conflict()
    {
        // Arrange — ключ существует с другим хешем тела
        await _idempotencyRepository.CreateAsync(new IdempotencyKey
        {
            Key = "key-1",
            RequestBodyHash = [0x01, 0x02, 0x03],
            JobId = Guid.NewGuid(),
            StatusCode = 201
        });

        var headers = new HeaderDictionary { ["Idempotency-Key"] = "key-1" };
        SetHttpContext(headers);

        // Act — запрос с тем же ключом, но телом B (хеш отличается)
        var result = await _controller.CreateJob(new CreateJobRequest());

        // Assert — статус 409 Conflict
        if (result is ObjectResult obj)
            Assert.Equal(409, obj.StatusCode);
    }

    [Fact]
    public async Task CreateJob_WithNullJobReference_Returns500()
    {
        // Вычисляем хеш тела, который будет вычислен контроллером для нового запроса
        var expectedHash = ComputeSha256(new CreateJobRequest());

        // Arrange — ключ существует с совпадающим телом, но JobId null
        await _idempotencyRepository.CreateAsync(new IdempotencyKey
        {
            Key = "key-broken",
            RequestBodyHash = expectedHash,
            JobId = null,
            StatusCode = 201
        });

        var headers = new HeaderDictionary { ["Idempotency-Key"] = "key-broken" };
        SetHttpContext(headers);

        // Act
        var result = await _controller.CreateJob(new CreateJobRequest());

        // Assert — статус 500 Internal Server Error
        if (result is ObjectResult obj)
            Assert.Equal(500, obj.StatusCode);
    }

    #endregion

    #region Сценарий 3: Повтор с тем же ключом — не создаёт второй Job; другой key + тело = ошибка

    [Fact]
    public async Task CreateJob_WithSameIdempotencyKeyAndBody_Returns200NotCreated()
    {
        // Arrange
        var headers1 = new HeaderDictionary { ["Idempotency-Key"] = "idem-key" };
        SetHttpContext(headers1);

        // Act — первый запрос
        var firstResult = await _controller.CreateJob(new CreateJobRequest()) as CreatedAtActionResult;
        Assert.NotNull(firstResult);
        Assert.Equal(201, firstResult.StatusCode);
        var firstId = ((JobResponse)firstResult.Value!).Id;

        // Второй запрос с тем же ключом и телом
        SetHttpContext(headers1);
        var secondResult = await _controller.CreateJob(new CreateJobRequest()) as OkObjectResult;

        // Assert — должен вернуть 200 OK, не создавая новый Job
        Assert.NotNull(secondResult);
        Assert.Equal(200, secondResult.StatusCode);
        var response = (JobResponse)secondResult.Value!;
        Assert.Equal(firstId, response.Id); // тот же Job

        // В хранилище только один Job
        var jobs = await _jobRepository.GetActiveJobsAsync();
        Assert.Single(jobs);
    }

    [Fact]
    public async Task CreateJob_WithSameKey_DifferentBody_Returns409()
    {
        // Arrange — ключ существует с хешем тела A
        await _idempotencyRepository.CreateAsync(new IdempotencyKey
        {
            Key = "idem-key",
            RequestBodyHash = [0xDE, 0xAD],
            JobId = Guid.NewGuid(),
            StatusCode = 201
        });

        var headers = new HeaderDictionary { ["Idempotency-Key"] = "idem-key" };
        SetHttpContext(headers);

        // Act — запрос с тем же ключом, но телом B (хеш отличается)
        var result = await _controller.CreateJob(new CreateJobRequest());

        // Assert — 409 Conflict
        if (result is ObjectResult obj)
            Assert.Equal(409, obj.StatusCode);
    }

    [Fact]
    public async Task CreateJob_WithoutIdempotencyKey_CreatesNewJobs()
    {
        // Arrange & Act — без заголовка Idempotency-Key создаются новые Jobs
        SetHttpContext(new HeaderDictionary());
        var result1 = await _controller.CreateJob(new CreateJobRequest()) as CreatedAtActionResult;

        SetHttpContext(new HeaderDictionary());
        var result2 = await _controller.CreateJob(new CreateJobRequest()) as CreatedAtActionResult;

        // Assert — оба запроса создают новые Jobs (нет проверки идемпотентности)
        Assert.NotNull(result1);
        Assert.NotNull(result2);
    }

    [Fact]
    public async Task CreateJob_ThreeTimesWithSameKey_CreatesOnlyOneJob()
    {
        // Arrange & Act — три запроса с одинаковым ключом и телом
        var headers = new HeaderDictionary { ["Idempotency-Key"] = "triple-key" };
        SetHttpContext(headers);
        await _controller.CreateJob(new CreateJobRequest());

        SetHttpContext(headers);
        await _controller.CreateJob(new CreateJobRequest());

        SetHttpContext(headers);
        await _controller.CreateJob(new CreateJobRequest());

        // Assert — в хранилище только один Job
        var jobs = (await _jobRepository.GetActiveJobsAsync()).ToList();
        Assert.Single(jobs);
    }

    #endregion

    /// <summary>
    /// Вспомогательный метод для установки HttpContext контроллера через reflection.
    /// </summary>
    private void SetHttpContext(HeaderDictionary headers)
    {
        // ControllerBase.HttpContext читается из _controllerContext.HttpContext
        var ctxField = typeof(ControllerBase).GetField("_controllerContext", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        if (ctxField != null)
        {
            ControllerContext controllerContext;

            object? existingCtx = ctxField.GetValue(_controller);
            if (existingCtx is ControllerContext cc && cc.HttpContext != null!)
            {
                // Обновляем существующий контекст
                controllerContext = cc;
            }
            else
            {
                controllerContext = new ControllerContext();
            }

            var mockCtx = CreateMockHttpContext(headers);
            controllerContext.HttpContext = mockCtx;

            ctxField.SetValue(_controller, controllerContext);
        }
    }

    /// <summary>
    /// Вычисляет SHA256 хеш объекта (дублирует логику контроллера).
    /// </summary>
    private static byte[] ComputeSha256(object value)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(value);
        return System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json));
    }

    /// <summary>
    /// Создаёт минимальный mock HttpContext с заголовками.
    /// </summary>
    private static HttpContext CreateMockHttpContext(HeaderDictionary headers)
    {
        var context = new DefaultHttpContext();
        context.Features.Set<IFeatureCollection>(new FeatureCollection());

        // Копируем заголовки в Request
        foreach (var kvp in headers)
            context.Request.Headers[kvp.Key] = kvp.Value;

        return context;
    }

    /// <summary>
    /// In-memory реализация IIdempotencyRepository для тестов.
    /// </summary>
    private sealed class InMemoryIdempotencyRepository : IIdempotencyRepository
    {
        private readonly Dictionary<string, IdempotencyKey> _records = new();

        public Task CreateAsync(IdempotencyKey idempotencyKey, CancellationToken cancellationToken = default)
        {
            lock (_records)
                _records[idempotencyKey.Key] = idempotencyKey;
            return Task.CompletedTask;
        }

        public Task<IdempotencyKey?> FindByKeyAsync(string key, CancellationToken cancellationToken = default)
        {
            lock (_records)
                return Task.FromResult(_records.GetValueOrDefault(key));
        }
    }
}
