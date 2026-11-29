using System.ComponentModel.DataAnnotations;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;

namespace GrafanaReports.Infrastructure.Data.Entities;

public class UserEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required, MaxLength(256)]
    public string Username { get; set; } = string.Empty;

    [Required]
    public string PasswordHash { get; set; } = string.Empty;

    [Required]
    public Role Role { get; set; }

    public bool IsActive { get; set; } = true;

    public User ToDomain()
    {
        var user = new User
        {
            Id = Id,
            Username = Username,
            PasswordHash = PasswordHash,
            Role = Role,
            IsActive = IsActive,
        };
        return user;
    }

    public static UserEntity FromDomain(User domain)
    {
        return new UserEntity()
        {
            Id = domain.Id,
            Username = domain.Username,
            PasswordHash = domain.PasswordHash,
            Role = domain.Role,
            IsActive = domain.IsActive,
        };
    }
}
