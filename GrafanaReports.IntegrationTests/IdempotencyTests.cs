using System.Net;
using System.Net.Http.Json;
using GrafanaReports.API.Dtos;
using GrafanaReports.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Идемпотентность POST /api/job по заголовку Idempotency-Key.
/// Количество Job проверяем прямо в БД, а не через API: список активных Job фильтрует по состоянию.
/// </summary>
public sealed class IdempotencyTests : IDisposable
{
    private const string Header = "Idempotency-Key";

    private readonly ApiFactory _factory = new();

    public IdempotencyTests() => _factory.MigrateDatabase();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task CreateJob_SameKeyAndSameBody_ReturnsPreviousJobWithoutCreatingNew()
    {
        // Arrange
        var client = await CreateAdminClientAsync();
        var body = new CreateJobRequest { ReportName = "weekly" };
        var key = Guid.NewGuid().ToString();
        var first = await PostAsync(client, body, key);
        var firstJob = await first.Content.ReadFromJsonAsync<JobResponse>();

        // Act
        var second = await PostAsync(client, body, key);

        // Assert
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var secondJob = await second.Content.ReadFromJsonAsync<JobResponse>();
        Assert.Equal(firstJob!.Id, secondJob!.Id);
        Assert.Equal(firstJob.State, secondJob.State);
        Assert.Equal(1, await CountJobsInDatabaseAsync());
    }

    [Fact]
    public async Task CreateJob_SameKeyAndDifferentBody_Returns409ProblemDetailsWithoutCreatingNew()
    {
        // Arrange
        var client = await CreateAdminClientAsync();
        var key = Guid.NewGuid().ToString();
        await PostAsync(client, new CreateJobRequest { ReportName = "weekly" }, key);

        // Act
        var response = await PostAsync(client, new CreateJobRequest { ReportName = "monthly" }, key);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>();
        Assert.Equal(409, problem!.Status);
        Assert.Contains(key, problem.Detail);
        Assert.Equal(1, await CountJobsInDatabaseAsync());
    }

    [Fact]
    public async Task CreateJob_DifferentKeysAndSameBody_CreatesTwoJobs()
    {
        // Arrange
        var client = await CreateAdminClientAsync();
        var body = new CreateJobRequest { ReportName = "weekly" };

        // Act
        var first = await PostAsync(client, body, Guid.NewGuid().ToString());
        var second = await PostAsync(client, body, Guid.NewGuid().ToString());

        // Assert
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(2, await CountJobsInDatabaseAsync());
    }

    [Fact]
    public async Task CreateJob_NoKeyTwice_CreatesTwoJobs()
    {
        // Arrange
        var client = await CreateAdminClientAsync();
        var body = new CreateJobRequest { ReportName = "weekly" };

        // Act
        var first = await PostAsync(client, body, key: null);
        var second = await PostAsync(client, body, key: null);

        // Assert
        var firstJob = await first.Content.ReadFromJsonAsync<JobResponse>();
        var secondJob = await second.Content.ReadFromJsonAsync<JobResponse>();
        Assert.NotEqual(firstJob!.Id, secondJob!.Id);
        Assert.Equal(2, await CountJobsInDatabaseAsync());
    }

    private Task<HttpClient> CreateAdminClientAsync() =>
        _factory.CreateAuthorizedClientAsync(ApiFactory.AdminUsername, ApiFactory.AdminPassword);

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, CreateJobRequest body, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/job") { Content = JsonContent.Create(body) };
        if (key is not null)
            request.Headers.Add(Header, key);
        return client.SendAsync(request);
    }

    private async Task<int> CountJobsInDatabaseAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Jobs.CountAsync();
    }
}
