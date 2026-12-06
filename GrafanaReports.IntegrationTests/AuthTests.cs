using System.Net;
using System.Net.Http.Json;
using GrafanaReports.API.Dtos;

namespace GrafanaReports.IntegrationTests;

/// <summary>
/// Вход через POST /api/auth/login с пользователями из сидов миграций.
/// </summary>
public sealed class AuthTests : IDisposable
{
    private readonly ApiFactory _factory = new();

    public AuthTests() => _factory.MigrateDatabase();

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData(ApiFactory.AdminUsername, ApiFactory.AdminPassword, "Administrator")]
    [InlineData(ApiFactory.ViewerUsername, ApiFactory.ViewerPassword, "Viewer")]
    public async Task Login_SeededUserWithCorrectPassword_ReturnsTokenAndRole(
        string username, string password, string expectedRole)
    {
        // Arrange
        var client = _factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Username = username, Password = password });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.False(string.IsNullOrEmpty(login!.Token));
        Assert.Equal(expectedRole, login.Role);
    }

    [Fact]
    public async Task Login_WrongPassword_Returns401()
    {
        // Arrange
        var client = _factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Username = ApiFactory.AdminUsername, Password = "wrong-password" });

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
