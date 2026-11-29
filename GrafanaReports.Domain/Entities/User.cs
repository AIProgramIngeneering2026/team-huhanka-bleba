using GrafanaReports.Domain.Enums;

namespace GrafanaReports.Domain.Entities;

public class User
{
    public Guid Id { get; set; }

    public string Username { get; set; }

    public string PasswordHash { get; set; }

    public Role Role { get; set; }

    public bool IsActive { get; set; } = true;
}