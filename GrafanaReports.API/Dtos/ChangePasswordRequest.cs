namespace GrafanaReports.API.Dtos;

/// <summary>
/// Запрос на смену пароля пользователя.
/// </summary>
public class ChangePasswordRequest
{
    /// <summary>
    /// Идентификатор пользователя, пароль которого меняется.
    /// Должен совпадать с ID авторизованного пользователя.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Имя пользователя (для поиска аккаунта).
    /// </summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Новый пароль.
    /// </summary>
    public string NewPassword { get; set; } = string.Empty;
}
