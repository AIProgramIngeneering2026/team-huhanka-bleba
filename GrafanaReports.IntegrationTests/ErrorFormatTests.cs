using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GrafanaReports.API.Dtos;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Ошибки API приходят в едином формате ProblemDetails (RFC 7807)
/// с правильным HTTP-статусом — и из контроллеров, и из middleware (авторизация, маршрутизация).
/// </summary>
public sealed class ErrorFormatTests : IDisposable
{
    private const string ProblemJson = "application/problem+json";

    private readonly ApiFactory _factory = new();

    public ErrorFormatTests() => _factory.MigrateDatabase();

    public void Dispose() => _factory.Dispose();

    public enum Caller
    {
        Anonymous,
        Viewer,
        Admin
    }

    /// <summary>
    /// Разные ошибки — один формат. Каждая строка: кто вызывает, что вызывает, какой статус ожидаем.
    /// </summary>
    public static TheoryData<string, Caller, HttpMethod, string, HttpStatusCode> Errors => new()
    {
        { "нет токена", Caller.Anonymous, HttpMethod.Get, "/api/job", HttpStatusCode.Unauthorized },
        { "роль не позволяет создать Job", Caller.Viewer, HttpMethod.Post, "/api/job", HttpStatusCode.Forbidden },
        { "несуществующий Job", Caller.Admin, HttpMethod.Get, $"/api/job/{Guid.NewGuid()}", HttpStatusCode.NotFound },
        { "неизвестная операция (маршрут)", Caller.Admin, HttpMethod.Get, "/api/unknown-operation", HttpStatusCode.NotFound },
        { "неверный метод", Caller.Admin, HttpMethod.Delete, "/api/job", HttpStatusCode.MethodNotAllowed }
    };

    [Theory]
    [MemberData(nameof(Errors))]
    public async Task Request_ErrorCase_ReturnsProblemDetailsWithMatchingStatus(
        string errorCase, Caller caller, HttpMethod method, string url, HttpStatusCode expectedStatus)
    {
        // Arrange
        var client = await CreateClientAsync(caller);
        var request = new HttpRequestMessage(method, url);
        if (method == HttpMethod.Post)
            request.Content = JsonContent.Create(new CreateJobRequest());

        // Act
        var response = await client.SendAsync(request);

        // Assert
        Assert.True(expectedStatus == response.StatusCode, $"{errorCase}: ожидали {expectedStatus}, получили {response.StatusCode}");
        await AssertProblemDetailsAsync(response, expectedStatus);
    }

    [Fact]
    public async Task GetJob_OtherUsersJob_Returns403ProblemDetails()
    {
        // Arrange
        var admin = await CreateClientAsync(Caller.Admin);
        var created = await (await admin.PostAsJsonAsync("/api/job", new CreateJobRequest()))
            .Content.ReadFromJsonAsync<JobResponse>();
        var viewer = await CreateClientAsync(Caller.Viewer);

        // Act
        var response = await viewer.GetAsync($"/api/job/{created!.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertProblemDetailsAsync(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateJob_ReportNameTooLong_Returns400WithFieldName()
    {
        // Arrange
        var client = await CreateClientAsync(Caller.Admin);

        // Act
        var response = await client.PostAsJsonAsync("/api/job", new CreateJobRequest { ReportName = new string('x', 201) });

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await AssertProblemDetailsAsync(response, HttpStatusCode.BadRequest);
        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty(nameof(CreateJobRequest.ReportName), out _),
            $"В errors нет поля ReportName: {errors}");
    }

    [Fact]
    public async Task CreateJob_MalformedJson_Returns400ProblemDetails()
    {
        // Arrange
        var client = await CreateClientAsync(Caller.Admin);
        var body = new StringContent("{\"reportName\": ", Encoding.UTF8, "application/json");

        // Act
        var response = await client.PostAsync("/api/job", body);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertProblemDetailsAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateJob_ErrorResponse_CreatesNoJob()
    {
        // Arrange
        var viewer = await CreateClientAsync(Caller.Viewer);
        var admin = await CreateClientAsync(Caller.Admin);

        // Act
        await viewer.PostAsJsonAsync("/api/job", new CreateJobRequest());
        await admin.PostAsJsonAsync("/api/job", new CreateJobRequest { ReportName = new string('x', 201) });

        // Assert
        var jobs = await admin.GetFromJsonAsync<List<JobResponse>>("/api/job");
        Assert.Empty(jobs!);
    }

    private Task<HttpClient> CreateClientAsync(Caller caller) => caller switch
    {
        Caller.Admin => _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword),
        Caller.Viewer => _factory.CreateAuthorizedClientAsync(ApiFactory.ViewerUsername, ApiFactory.ViewerPassword),
        _ => Task.FromResult(_factory.CreateClient())
    };

    private static async Task<JsonElement> AssertProblemDetailsAsync(HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)expectedStatus, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("title").GetString()));
        return problem;
    }
}
