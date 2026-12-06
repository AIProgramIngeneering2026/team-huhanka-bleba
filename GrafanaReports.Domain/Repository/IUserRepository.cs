using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;

namespace GrafanaReports.Domain.Repository;

public interface IUserRepository
{
    Task<User?> FindByUsernameAsync(string username, CancellationToken cancellationToken = default);
    Task<bool> ValidatePasswordAsync(User user, string password, CancellationToken cancellationToken = default);
    Task CreateUserAsync(User user, string password, CancellationToken cancellationToken = default);
    Task<Role?> GetRoleAsync(Guid userId, CancellationToken cancellationToken = default);
}
