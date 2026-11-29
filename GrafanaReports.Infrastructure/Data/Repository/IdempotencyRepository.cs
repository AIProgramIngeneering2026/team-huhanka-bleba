using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GrafanaReports.Infrastructure.Data.Repository;

/// <summary>
/// EF Core-реализация репозитория ключей идемпотентности.
/// </summary>
public class IdempotencyRepository : IIdempotencyRepository
{
    private readonly AppDbContext _context;

    public IdempotencyRepository(AppDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public async Task<IdempotencyKey?> FindByKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        var entity = await _context.IdempotencyKeys
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Key == key, cancellationToken);

        return entity?.ToDomain();
    }

    public async Task CreateAsync(IdempotencyKey idempotencyKey, CancellationToken cancellationToken = default)
    {
        var entity = IdempotencyKeyEntity.FromDomain(idempotencyKey);
        await _context.IdempotencyKeys.AddAsync(entity, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }
}
