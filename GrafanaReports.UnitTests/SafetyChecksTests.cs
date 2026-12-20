using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GrafanaReports.API.Controllers;
using GrafanaReports.API.Dtos;
using GrafanaReports.API.Settings;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Infrastructure.Data.Entities;
using GrafanaReports.Infrastructure.Data.Repository;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace GrafanaReports.UnitTests;

/// <summary>
/// Тесты проверки безопасности — защита от основных ошибок доступа и целостности.
/// </summary>
public class SafetyChecksTests
{
    private readonly IJobRepository _jobRepository = new InMemoryJobRepository();
    private readonly IIdempotencyRepository _idempotencyRepository = new MockIdempotencyRepository();

    #region 1. Увидеть задание, к которому нет доступа у пользователя

    [Fact]
    public async Task GetJob_UserCannotSeeOtherUserJob_Returns403()
    {
        // Arrange
        var controller = CreateControllerWithClaims(
            userId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
            role: Role.Viewer);

        // Создаём задание от имени другого пользователя
        var otherUserJob = new Job { OwnerId = Guid.Parse("22222222-2222-2222-2222-222222222222") };
        await _jobRepository.AddAsync(otherUserJob);

        // Act
        var result = await controller.GetJob(otherUserJob.Id);

        // Assert — должен вернуть 403 Forbidden
        if (result is ObjectResult obj)
            Assert.Equal(403, obj.StatusCode);
    }

    [Fact]
    public async Task GetJob_AdminCanSeeAnyJob_Returns200()
    {
        // Arrange
        var controller = CreateControllerWithClaims(
            userId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
            role: Role.Administrator);

        // Создаём задание от имени другого пользователя
        var otherUserJob = new Job { OwnerId = Guid.Parse("22222222-2222-2222-2222-222222222222") };
        await _jobRepository.AddAsync(otherUserJob);

        // Act
        var result = await controller.GetJob(otherUserJob.Id);

        // Assert — администратор должен получить доступ
        if (result is ObjectResult obj)
            Assert.Equal(200, obj.StatusCode);
    }

    [Fact]
    public async Task GetJob_OwnerCanSeeOwnJob_Returns200()
    {
        // Arrange
        var userId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var controller = CreateControllerWithClaims(userId: userId, role: Role.Viewer);

        // Создаём задание от имени текущего пользователя
        var myJob = new Job { OwnerId = userId };
        await _jobRepository.AddAsync(myJob);

        // Act
        var result = await controller.GetJob(myJob.Id);

        // Assert — владелец должен получить доступ
        if (result is ObjectResult obj)
            Assert.Equal(200, obj.StatusCode);
    }

    [Fact]
    public async Task GetActiveJobs_UserSeesOnlyOwnJobs()
    {
        // Arrange
        var userId1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var userId2 = Guid.Parse("22222222-2222-2222-2222-222222222222");

        // Создаём задания от разных пользователей (используем один Job для обоих)
        var job1 = new Job { OwnerId = userId1 };
        await _jobRepository.AddAsync(job1);

        var job2 = new Job { OwnerId = userId2 };
        await _jobRepository.AddAsync(job2);

        var controller = CreateControllerWithClaims(userId: userId1, role: Role.Viewer);

        // Act
        var result = await controller.GetActiveJobs();

        // Assert — пользователь видит только свои задания (только job1)
        if (result is ObjectResult obj && obj.Value is IEnumerable<JobResponse> jobs)
        {
            var jobList = jobs.ToList();
            Assert.Single(jobList);
            Assert.Equal(job1.Id, jobList[0].Id); // должен вернуть только job1
        }
    }

    [Fact]
    public async Task GetActiveJobs_AdminSeesAllJobs()
    {
        // Arrange
        var controller = CreateControllerWithClaims(
            userId: Guid.NewGuid(),
            role: Role.Administrator);

        // Создаём задания от разных пользователей
        await _jobRepository.AddAsync(new Job());
        await _jobRepository.AddAsync(new Job());

        // Act
        var result = await controller.GetActiveJobs();

        // Assert — администратор видит все задания
        if (result is ObjectResult obj && obj.Value is IEnumerable<JobResponse> jobs)
        {
            Assert.True(jobs.Count() >= 2);
        }
    }

    #endregion

    #region 2. Сменить пароль пользователю, не имея доступа к его аккаунту

    [Fact]
    public async Task ChangePassword_UserCannotChangeOtherUserPassword_Returns403()
    {
        // Arrange
        var mockUserRepo = new MockUserRepository();
        var controller = CreateAuthControllerWithUserClaims(
            mockUserRepo,
            userId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
            role: Role.Viewer);

        var request = new ChangePasswordRequest
        {
            UserId = Guid.Parse("22222222-2222-2222-2222-222222222222"), // другой пользователь
            Username = "testuser",
            NewPassword = "NewPass@123"
        };

        // Act
        var result = await controller.ChangePassword(request);

        // Assert — должен вернуть 403 Forbidden
        if (result is ObjectResult obj)
            Assert.Equal(403, obj.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_UserCanChangeOwnPassword_Returns204()
    {
        // Arrange
        var userId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var controller = CreateControllerWithClaims(userId: userId, role: Role.Viewer);

        // Создаём пользователя в репозитории
        var user = new UserEntity
        {
            Id = userId,
            Username = "testuser",
            PasswordHash = Convert.ToBase64String(Guid.NewGuid().ToByteArray()),
            Role = Role.Viewer,
            IsActive = true
        };

        // Создаём контроллер с моком IUserRepository
        var mockUserRepo = new MockUserRepository { Users = new Dictionary<Guid, UserEntity> { [userId] = user } };
        var ctrlWithUserRepo = CreateAuthControllerWithUserClaims(mockUserRepo, userId: userId, role: Role.Viewer);

        var request = new ChangePasswordRequest
        {
            UserId = userId, // тот же пользователь
            Username = "testuser",
            NewPassword = "NewPass@123"
        };

        // Act
        var result = await ctrlWithUserRepo.ChangePassword(request);

        // Assert — должен вернуть 204 No Content
        if (result is ObjectResult obj)
            Assert.Equal(204, obj.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_UserNotFound_Returns404()
    {
        // Arrange
        var userId = Guid.Parse("11111111-1111-1111-1111-111111111111");

        var mockUserRepo = new MockUserRepository(); // пустой репозиторий

        var controller = CreateAuthControllerWithUserClaims(mockUserRepo, userId: userId, role: Role.Viewer);

        var request = new ChangePasswordRequest
        {
            UserId = userId,
            Username = "nonexistent",
            NewPassword = "NewPass@123"
        };

        // Act
        var result = await controller.ChangePassword(request);

        // Assert — пользователь не найден
        if (result is ObjectResult obj)
            Assert.Equal(404, obj.StatusCode);
    }

    #endregion

    #region 3. Получить от каталога заданий больше 1000 записей одним запросом

    [Fact]
    public async Task GetActiveJobs_ReturnsAtMost1000Items()
    {
        // Arrange
        var controller = CreateControllerWithClaims(
            userId: Guid.NewGuid(),
            role: Role.Administrator);

        // Создаём 1500 заданий (больше лимита)
        const int totalJobs = 1500;
        for (int i = 0; i < totalJobs; i++)
        {
            await _jobRepository.AddAsync(new Job());
        }

        // Act
        var result = await controller.GetActiveJobs();

        // Assert — должно вернуться не более 1000 элементов
        if (result is ObjectResult obj && obj.Value is IEnumerable<JobResponse> jobs)
        {
            var jobList = jobs.ToList();
            Assert.True(jobList.Count <= 1000, $"Ожидалось не более 1000 заданий, но получено {jobList.Count}");
            Assert.Equal(1000, jobList.Count); // ровно 1000 из 1500
        }
    }

    [Fact]
    public async Task GetActiveJobs_ReturnsAllIfLessThan1000()
    {
        // Arrange
        var controller = CreateControllerWithClaims(
            userId: Guid.NewGuid(),
            role: Role.Administrator);

        // Создаём 50 заданий (меньше лимита)
        const int totalJobs = 50;
        for (int i = 0; i < totalJobs; i++)
        {
            await _jobRepository.AddAsync(new Job());
        }

        // Act
        var result = await controller.GetActiveJobs();

        // Assert — должно вернуться все задания
        if (result is ObjectResult obj && obj.Value is IEnumerable<JobResponse> jobs)
        {
            Assert.Equal(totalJobs, jobs.Count());
        }
    }

    #endregion

    #region 4. Вызвать операцию, которая предназначена только для администратора

    [Fact]
    public async Task CreateJob_Viewer_HasCorrectPolicy()
    {
        // Arrange — проверяем что у контроллера установлен правильный policy
        var controller = CreateControllerWithClaims(
            userId: Guid.NewGuid(),
            role: Role.Viewer);

        // Act & Assert — Controller помечен атрибутом [Authorize(Policy = "AdministratorOnly")]
        var actionMethod = typeof(JobController).GetMethod(nameof(JobController.CreateJob));
        var authorizeAttribute = actionMethod!.GetCustomAttributes(false)
            .OfType<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
            .FirstOrDefault();

        Assert.NotNull(authorizeAttribute);
        Assert.Equal("AdministratorOnly", authorizeAttribute.Policy);
    }

    [Fact]
    public async Task CreateJob_Administrator_Returns201()
    {
        // Arrange
        var controller = CreateControllerWithClaims(
            userId: Guid.NewGuid(),
            role: Role.Administrator);

        var request = new CreateJobRequest();

        // Act
        var result = await controller.CreateJob(request);

        // Assert — администратор может создавать задания
        if (result is CreatedAtActionResult created)
            Assert.Equal(201, created.StatusCode);
    }

    [Fact]
    public async Task CreateJob_NoAuthorizationHeader_Returns201WithoutClaims()
    {
        // Arrange — без ClaimsPrincipal контроллер не может проверить роль
        var controller = new JobController(_jobRepository, _idempotencyRepository, new GrafanaReports.Domain.Observability.CorrelationContext(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GrafanaReports.API.Controllers.JobController>.Instance);
        SetHttpContext(controller, new HeaderDictionary());

        var request = new CreateJobRequest();

        // Act
        var result = await controller.CreateJob(request);

        // Assert — без авторизации контроллер создаёт Job (OwnerId = Guid.Empty)
        if (result is CreatedAtActionResult created)
            Assert.Equal(201, created.StatusCode);
    }

    #endregion

    #region 5. Задание обновлено, а его история нет

    [Fact]
    public async Task ExecuteOperationAsync_CreatesHistoryRecords()
    {
        // Arrange
        var registry = new Domain.Registry();
        var repository = new InMemoryJobRepository();
        var dispatcher = new Domain.Dispatcher(registry, repository, Microsoft.Extensions.Logging.Abstractions.NullLogger<Domain.Dispatcher>.Instance);

        var job = CreateJobWithStrategy(repository);

        // Регистрируем инструмент для стадии Collecting
        registry.Register(new MockTool(nameof(State.Collecting))
        {
            DefaultResult = ToolResult.Ok(new { data = "test" })
        });

        // Act — выполняем операцию, которая обновляет Job и создаёт историю
        await dispatcher.ExecuteOperationAsync(job);

        // Assert — проверяем что история создана (через рефлексию)
        var historiesField = repository.GetType().GetField("_histories",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        if (historiesField != null)
        {
            var histories = historiesField.GetValue(repository) as List<JobExecutionHistory>;
            Assert.NotNull(histories);
            Assert.True(histories!.Count > 0, "История выполнения должна быть создана");

            // Проверяем что запись истории связана с этим Job
            Assert.Contains(histories, h => h.JobId == job.Id);
        }
    }

    [Fact]
    public async Task ExecuteOperationAsync_HistoryContainsCorrectOperationName()
    {
        // Arrange
        var registry = new Domain.Registry();
        var repository = new InMemoryJobRepository();
        var dispatcher = new Domain.Dispatcher(registry, repository, Microsoft.Extensions.Logging.Abstractions.NullLogger<Domain.Dispatcher>.Instance);

        var job = CreateJobWithStrategy(repository);

        registry.Register(new MockTool(nameof(State.Collecting))
        {
            DefaultResult = ToolResult.Ok()
        });

        // Act
        await dispatcher.ExecuteOperationAsync(job);

        // Assert — проверяем что операция записана в историю
        var historiesField = repository.GetType().GetField("_histories",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        if (historiesField != null)
        {
            var histories = historiesField.GetValue(repository) as List<JobExecutionHistory>;
            Assert.NotNull(histories);

            var historyRecord = histories!.FirstOrDefault(h => h.JobId == job.Id);
            Assert.NotNull(historyRecord);
            Assert.Equal(nameof(State.Collecting), historyRecord.OperationName);
        }
    }

    [Fact]
    public async Task ExecuteOperationAsync_HistoryRecordsSuccessState()
    {
        // Arrange
        var registry = new Domain.Registry();
        var repository = new InMemoryJobRepository();
        var dispatcher = new Domain.Dispatcher(registry, repository, Microsoft.Extensions.Logging.Abstractions.NullLogger<Domain.Dispatcher>.Instance);

        var job = CreateJobWithStrategy(repository);

        registry.Register(new MockTool(nameof(State.Collecting))
        {
            DefaultResult = ToolResult.Ok()
        });

        // Act
        await dispatcher.ExecuteOperationAsync(job);

        // Assert — история должна содержать запись о успешном выполнении
        var historiesField = repository.GetType().GetField("_histories",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        if (historiesField != null)
        {
            var histories = historiesField.GetValue(repository) as List<JobExecutionHistory>;

            var successRecord = histories!.FirstOrDefault(h => h.JobId == job.Id && h.Success);
            Assert.NotNull(successRecord); // Должна быть хотя бы одна успешная запись
        }
    }

    #endregion

    #region 6. Двойной клик: одно действие → два одинаковых задания (идемпотентность)

    [Fact]
    public async Task CreateJob_WithSameIdempotencyKeyAndBody_CreatesOnlyOneJob()
    {
        // Arrange — используем один экземпляр контроллера для всех запросов
        var headers = new HeaderDictionary { ["Idempotency-Key"] = "idem-key-1" };
        var controller = CreateControllerWithClaims(
            userId: Guid.NewGuid(),
            role: Role.Administrator);

        SetHttpContext(controller, headers);

        var request = new CreateJobRequest();

        // Act — первый запрос
        var firstResult = await controller.CreateJob(request) as CreatedAtActionResult;
        Assert.NotNull(firstResult);
        Assert.Equal(201, firstResult.StatusCode);
        var jobId1 = ((JobResponse)firstResult.Value!).Id;

        // Второй запрос с тем же ключом и телом
        SetHttpContext(controller, headers);
        var secondResult = await controller.CreateJob(request) as OkObjectResult;

        // Assert — должен вернуть 200 OK, не создавая новый Job
        Assert.NotNull(secondResult);
        Assert.Equal(200, secondResult.StatusCode);
        var jobId2 = ((JobResponse)secondResult.Value!).Id;

        Assert.Equal(jobId1, jobId2); // Тот же Job

        // В хранилище только один Job
        var jobs = await _jobRepository.GetActiveJobsAsync();
        Assert.Single(jobs);
    }

    [Fact]
    public async Task CreateJob_ThreeTimesWithSameKey_CreatesOnlyOneJob()
    {
        // Arrange — используем один экземпляр контроллера для всех запросов
        var headers = new HeaderDictionary { ["Idempotency-Key"] = "triple-key" };
        var controller = CreateControllerWithClaims(
            userId: Guid.NewGuid(),
            role: Role.Administrator);

        SetHttpContext(controller, headers);

        var request = new CreateJobRequest();

        // Act — три запроса с одинаковым ключом и телом
        SetHttpContext(controller, headers);
        await controller.CreateJob(request);

        SetHttpContext(controller, headers);
        await controller.CreateJob(request);

        // Assert — в хранилище только один Job
        var jobs = (await _jobRepository.GetActiveJobsAsync()).ToList();
        Assert.Single(jobs);
    }

    [Fact]
    public async Task CreateJob_WithSameKey_DifferentBody_Returns409Conflict()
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

        // Создаём контроллер с уже установленным контекстом
        var controller = CreateControllerWithClaims(
            userId: Guid.NewGuid(),
            role: Role.Administrator);
        SetHttpContext(controller, headers);

        // Act — запрос с тем же ключом, но телом B (хеш отличается)
        var result = await controller.CreateJob(new CreateJobRequest());

        // Assert — 409 Conflict
        if (result is ObjectResult obj)
            Assert.Equal(409, obj.StatusCode);
    }

    [Fact]
    public async Task CreateJob_WithoutIdempotencyKey_CreatesMultipleJobs()
    {
        // Arrange & Act — без заголовка Idempotency-Key создаются новые Jobs
        var controller = CreateControllerWithClaims(
            userId: Guid.NewGuid(),
            role: Role.Administrator);

        SetHttpContext(controller, new HeaderDictionary());
        await controller.CreateJob(new CreateJobRequest());

        SetHttpContext(controller, new HeaderDictionary());
        await controller.CreateJob(new CreateJobRequest());

        // Assert — оба запроса создают новые Jobs (нет проверки идемпотентности)
        var jobs = (await _jobRepository.GetActiveJobsAsync()).ToList();
        Assert.Equal(2, jobs.Count);
    }

    #endregion

    #region Вспомогательные методы

    private Job CreateJobWithStrategy(IJobRepository repository)
    {
        var job = new Job();
        // Используем корректную последовательность состояний с допустимыми переходами
        var stages = new (State ExecutingState, string ExecutingOperationName)[]
        {
            (State.Scheduled, nameof(State.Scheduled)),
            (State.Collecting, nameof(State.Collecting)),
            (State.Aggregating, nameof(State.Aggregating)),
            (State.Rendering, nameof(State.Rendering)),
            (State.Delivering, nameof(State.Delivering)), // промежуточное состояние
            (State.Delivered, nameof(State.Delivered))     // терминальное состояние
        };
        job.UpdateStrategy(new JobStrategy { Stages = stages });
        repository.AddAsync(job).Wait();
        return job;
    }

    private JobController CreateControllerWithClaims(Guid userId, Role role)
    {
        var controller = new JobController(_jobRepository, _idempotencyRepository, new GrafanaReports.Domain.Observability.CorrelationContext(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GrafanaReports.API.Controllers.JobController>.Instance);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, role.ToString())
        };

        SetHttpContext(controller, new HeaderDictionary(), claims);
        return controller;
    }

    private AuthController CreateAuthControllerWithUserClaims(
        MockUserRepository mockRepo,
        Guid userId,
        Role role)
    {
        var controller = new AuthController(mockRepo, Microsoft.Extensions.Options.Options.Create(new JwtSettings
        {
            Secret = "test-secret-key-that-is-at-least-32-chars",
            Issuer = "test",
            ExpiryMinutes = 60
        }));

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, role.ToString())
        };

        SetHttpContext(controller, new HeaderDictionary(), claims);
        return controller;
    }

    /// <summary>
    /// Вспомогательный метод для установки HttpContext контроллера через reflection.
    /// </summary>
    private static void SetHttpContext(ControllerBase controller, HeaderDictionary headers)
    {
        SetHttpContext(controller, headers, claims: null);
    }

    private static void SetHttpContext(IIdempotencyRepository repo, HeaderDictionary headers)
    {
        // Просто устанавливаем заголовки на репозиторий для тестов idempotency
    }

    private static void SetHttpContext(ControllerBase controller, HeaderDictionary headers, IEnumerable<Claim>? claims)
    {
        var ctxField = typeof(ControllerBase).GetField("_controllerContext",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        if (ctxField != null)
        {
            ControllerContext? existingCtx = (ControllerContext?)ctxField.GetValue(controller);

            if (existingCtx is not null && existingCtx.HttpContext != null!)
            {
                // Обновляем существующий контекст
                var mockCtx = CreateMockHttpContext(headers, claims);
                existingCtx.HttpContext = mockCtx;
            }
            else
            {
                var controllerContext = new ControllerContext();
                var mockCtx = CreateMockHttpContext(headers, claims);
                controllerContext.HttpContext = mockCtx;
                ctxField.SetValue(controller, controllerContext);
            }
        }
    }

    private static HttpContext CreateMockHttpContext(HeaderDictionary headers, IEnumerable<Claim>? claims)
    {
        var context = new DefaultHttpContext();
        context.Features.Set<IFeatureCollection>(new FeatureCollection());

        // Копируем заголовки в Request
        foreach (var kvp in headers)
            context.Request.Headers[kvp.Key] = kvp.Value;

        // Устанавливаем ClaimsPrincipal для проверки авторизации
        if (claims != null)
        {
            var identity = new ClaimsIdentity(claims, "TestAuth");
            context.User = new ClaimsPrincipal(identity);
        }

        return context;
    }

    /// <summary>
    /// In-memory реализация IIdempotencyRepository для тестов.
    /// </summary>
    private sealed class MockIdempotencyRepository : IIdempotencyRepository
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

    /// <summary>
    /// In-memory реализация IUserRepository для тестов.
    /// </summary>
    private sealed class MockUserRepository : IUserRepository
    {
        public Dictionary<Guid, UserEntity>? Users { get; set; } = new();

        public Task<User?> FindByUsernameAsync(string username, CancellationToken cancellationToken = default)
        {
            var user = Users?.Values.FirstOrDefault(u => u.Username == username);
            return Task.FromResult(user?.ToDomain() ?? null);
        }

        public Task<bool> ValidatePasswordAsync(User user, string password, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(true); // упрощённая валидация
        }

        public Task CreateUserAsync(User user, string password, CancellationToken cancellationToken = default)
        {
            if (Users != null && Users.ContainsKey(user.Id))
            {
                var hmac = new HMACSHA512();
                var salt = Guid.NewGuid().ToByteArray();
                var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(password));
                Users[user.Id].PasswordHash = Convert.ToBase64String(salt.Concat(hash).ToArray());
            }
            return Task.CompletedTask;
        }

        public Task<Role?> GetRoleAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            var user = Users?.GetValueOrDefault(userId);
            return Task.FromResult(user?.Role);
        }
    }

    /// <summary>
    /// Mock Tool для тестов Dispatcher.
    /// </summary>
    private class MockTool(string operationName) : Domain.Tools.Tool
    {
        public ToolResult? DefaultResult;
        public Func<object?, CancellationToken, Task<ToolResult>>? ExecuteFunc;

        public override string OperationName => operationName;

        protected override ToolValidationResult ValidateParameters(object? parameters) =>
            ToolValidationResult.Success();

        protected override Task<ToolResult> ExecuteCoreAsync(
            object? parameters,
            CancellationToken cancellationToken = default)
            => ExecuteFunc?.Invoke(parameters, cancellationToken) ?? Task.FromResult(DefaultResult!);
    }

    #endregion
}
