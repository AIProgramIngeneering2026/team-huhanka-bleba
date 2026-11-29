using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using GrafanaReports.API.Dtos;
using GrafanaReports.API.Settings;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Repository;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace GrafanaReports.API.Controllers;

/// <summary>
/// Контроллер аутентификации и авторизации.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IUserRepository _userRepository;
    private readonly JwtSettings _jwtSettings;

    /// <summary>
    /// Конструктор контроллера аутентификации.
    /// </summary>
    public AuthController(IUserRepository userRepository, IOptions<JwtSettings> jwtSettings)
    {
        _userRepository = userRepository;
        _jwtSettings = jwtSettings.Value;
    }

    /// <summary>
    /// Запрашивает идентификатор текущего пользователя из JWT.
    /// </summary>
    private Guid GetCurrentUserId()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier);
        return userIdClaim != null ? Guid.Parse(userIdClaim.Value) : Guid.Empty;
    }

    /// <summary>
    /// Аутентификация пользователя и получение JWT токена.
    /// </summary>
    /// <param name="request">Имя пользователя и пароль.</param>
    /// <returns>JWT токен и роль пользователя.</returns>
    [HttpPost("login")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var user = await _userRepository.FindByUsernameAsync(request.Username);

        if (user is null || !await _userRepository.ValidatePasswordAsync(user, request.Password))
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Invalid credentials",
                Detail = "Username or password is incorrect."
            });

        if (!user.IsActive)
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "User inactive",
                Detail = "User account is disabled."
            });

        var token = GenerateJwtToken(user);

        return Ok(new LoginResponse
        {
            Token = token,
            Role = user.Role.ToString()
        });
    }

    /// <summary>
    /// Смена пароля пользователя.
    /// Пользователь может сменить пароль только своего аккаунта.
    /// </summary>
    /// <param name="request">Идентификатор пользователя и новый пароль.</param>
    /// <returns>Результат операции.</returns>
    [HttpPut("password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var currentUserId = GetCurrentUserId();

        if (currentUserId == Guid.Empty || currentUserId != request.UserId)
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Access denied",
                Detail = $"User '{currentUserId}' does not have access to account '{request.UserId}'."
            });

        var user = await _userRepository.FindByUsernameAsync(request.Username);
        if (user is null)
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "User not found",
                Detail = $"User '{request.Username}' was not found."
            });

        await _userRepository.CreateUserAsync(user, request.NewPassword);

        return NoContent();
    }

    private string GenerateJwtToken(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.Username),
            new(ClaimTypes.Role, user.Role.ToString())
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _jwtSettings.Issuer,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_jwtSettings.ExpiryMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
