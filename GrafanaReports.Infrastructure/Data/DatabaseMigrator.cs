namespace GrafanaReports.Infrastructure.Data;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Applies database migrations on application startup.
/// </summary>
public sealed class DatabaseMigrator
{
    private readonly AppDbContext _dbContext;
    private readonly ILogger<DatabaseMigrator> _logger;

    public DatabaseMigrator(AppDbContext dbContext, ILogger<DatabaseMigrator> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    /// <summary>
    /// Applies pending migrations to the database.
    /// Safe to call multiple times - only applies new migrations.
    /// </summary>
    public void Migrate()
    {
        try
        {
            // Check if any migrations are pending
            var pendingMigrations = _dbContext.Database.GetPendingMigrations().ToList();

            if (!pendingMigrations.Any())
            {
                _logger.LogInformation("No pending migrations. Database is up to date.");
                return;
            }

            _logger.LogInformation(
                "Applying {Count} pending migration(s): {Migrations}",
                pendingMigrations.Count,
                string.Join(", ", pendingMigrations));

            _dbContext.Database.Migrate();
            _logger.LogInformation("Database migrations applied successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to apply database migrations.");
            throw;
        }
    }
}
