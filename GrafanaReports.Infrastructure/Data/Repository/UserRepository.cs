using System.Security.Cryptography;
using System.Text;
using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GrafanaReports.Infrastructure.Data.Repository;

public class UserRepository : IUserRepository
{
    private readonly AppDbContext _context;

    public UserRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<User?> FindByUsernameAsync(string username, CancellationToken cancellationToken = default)
    {
        return (await _context.Users.FirstOrDefaultAsync(u => u.Username == username, cancellationToken))?.ToDomain();
    }

    public async Task<bool> ValidatePasswordAsync(User user, string password, CancellationToken cancellationToken = default)
    {
        // Формат хранения: соль (ключ HMAC, по умолчанию 128 байт) + хеш HMACSHA512 (64 байта).
        const int hashLength = HMACSHA512.HashSizeInBytes;
        var hashedBytes = Convert.FromBase64String(user.PasswordHash);
        using var hmac = new HMACSHA512(hashedBytes[..^hashLength]);
        var computedHash = hmac.ComputeHash(Encoding.UTF8.GetBytes(password));
        return CryptographicOperations.FixedTimeEquals(computedHash, hashedBytes[^hashLength..]);
    }

    public async Task CreateUserAsync(User user, string password, CancellationToken cancellationToken = default)
    {
        using var hmac = new HMACSHA512();
        user.PasswordHash = Convert.ToBase64String(
            hmac.Key.Concat(hmac.ComputeHash(Encoding.UTF8.GetBytes(password))).ToArray());

        await _context.Users.AddAsync(UserEntity.FromDomain(user), cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<Role?> GetRoleAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await _context.Users.FindAsync([userId], cancellationToken);
        return user?.Role;
    }
}
