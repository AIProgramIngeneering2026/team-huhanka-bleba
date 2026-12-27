using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Exceptions;
using GrafanaReports.Domain.Repository;
using GrafanaReports.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace GrafanaReports.Infrastructure.Data.Repository;

/// <summary>
/// EF Core-хранилище предложений и решений (практика 8). Конфликт уникального
/// индекса (два конкурентных запроса анализа / два противоположных решения)
/// переводится в DuplicateRecordException — сервис не зависит от провайдера БД.
/// </summary>
public class JobSuggestionRepository : IJobSuggestionRepository
{
    private readonly AppDbContext _context;

    public JobSuggestionRepository(AppDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public async Task<JobSuggestion> AddAsync(JobSuggestion suggestion, CancellationToken cancellationToken = default)
    {
        try
        {
            _context.JobSuggestions.Add(JobSuggestionEntity.FromDomain(suggestion));
            await _context.SaveChangesAsync(cancellationToken);
            return suggestion;
        }
        catch (DbUpdateException)
        {
            throw new DuplicateRecordException("suggestion",
                $"Предложение для Job '{suggestion.JobId}' уже сохранено.");
        }
    }

    public async Task<JobSuggestion?> GetByJobIdAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        var entity = await _context.JobSuggestions
            .FirstOrDefaultAsync(s => s.JobId == jobId, cancellationToken);
        return entity?.ToDomain();
    }

    public async Task<JobSuggestion?> GetByIdAsync(Guid suggestionId, CancellationToken cancellationToken = default)
    {
        var entity = await _context.JobSuggestions.FindAsync([suggestionId], cancellationToken);
        return entity?.ToDomain();
    }

    public async Task<JobSuggestionDecision> AddDecisionAsync(
        JobSuggestionDecision decision, CancellationToken cancellationToken = default)
    {
        // Решение и статус предложения меняются вместе: в одной транзакции.
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            _context.JobSuggestionDecisions.Add(JobSuggestionDecisionEntity.FromDomain(decision));

            var suggestionEntity = await _context.JobSuggestions
                .FirstOrDefaultAsync(s => s.Id == decision.SuggestionId, cancellationToken);
            if (suggestionEntity is not null)
            {
                suggestionEntity.Status = decision.Decision == Domain.Enums.SuggestionDecisionType.Accept
                    ? Domain.Enums.SuggestionStatus.Accepted
                    : Domain.Enums.SuggestionStatus.Rejected;
            }

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return decision;
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            throw new DuplicateRecordException("decision",
                $"Решение по предложению '{decision.SuggestionId}' уже записано.");
        }
    }

    public async Task<JobSuggestionDecision?> GetDecisionAsync(
        Guid suggestionId, CancellationToken cancellationToken = default)
    {
        var entity = await _context.JobSuggestionDecisions
            .FirstOrDefaultAsync(d => d.SuggestionId == suggestionId, cancellationToken);
        return entity?.ToDomain();
    }
}