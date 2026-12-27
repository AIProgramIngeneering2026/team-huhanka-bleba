using GrafanaReports.Domain.Entities;
using GrafanaReports.Domain.Enums;
using GrafanaReports.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GrafanaReports.Infrastructure.Data;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

public sealed class AppDbContext : DbContext
{
    // IncludeFields: стадии стратегии — кортежи (State, string), у них поля Item1/Item2, а не свойства.
    // Без этой опции стратегия сохранялась как [{}, {}, ...] и после чтения из БД все стадии были пустыми.
    private static readonly JsonSerializerOptions JsonDefaults = new()
    {
        PropertyNameCaseInsensitive = true,
        IncludeFields = true
    };

    public DbSet<JobEntity> Jobs { get; set; } = null!;
    public DbSet<UserEntity> Users { get; set; } = null!;
    public DbSet<IdempotencyKeyEntity> IdempotencyKeys { get; set; } = null!;
    public DbSet<JobExecutionHistoryEntity> JobExecutionHistories { get; set; } = null!;
    public DbSet<JobSuggestionEntity> JobSuggestions { get; set; } = null!;
    public DbSet<JobSuggestionDecisionEntity> JobSuggestionDecisions { get; set; } = null!;

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<JobEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedOnAdd();
            entity.Property(e => e.State).HasConversion<string>();
            entity.Property(e => e.LastStateBeforeRetry).HasConversion<string?>();
            entity.Property(e => e.Strategy).HasConversion(
                new ValueConverter<JobStrategy, string>(
                    v => JsonSerializer.Serialize(v, JsonDefaults),
                    v => JsonSerializer.Deserialize<JobStrategy>(v, JsonDefaults) ?? new JobStrategy()));
            entity.Property(e => e.LastExecutedOperationName).HasMaxLength(256);
            entity.Property(e => e.CreatedCorrelationId).HasMaxLength(256);
        });

        modelBuilder.Entity<UserEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.Username).IsUnique();
            entity.Property(e => e.Username).IsRequired().HasMaxLength(256);
            entity.Property(e => e.PasswordHash).IsRequired();
            entity.Property(e => e.Role).HasConversion<string>();
        });

        modelBuilder.Entity<IdempotencyKeyEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.Key).IsUnique();
            entity.Property(e => e.Key).IsRequired().HasMaxLength(64);
            entity.Property(e => e.RequestBodyHash).IsRequired();
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        });

        modelBuilder.Entity<JobExecutionHistoryEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.JobId);
            entity.Property(e => e.OperationName).IsRequired().HasMaxLength(256);
            entity.Property(e => e.ResultDataJson).
                HasColumnName("ResultData");
            entity.Property(e => e.ErrorText).HasMaxLength(4096);
        });

        // Практика 8: предложения агента и решения оператора.
        // Уникальный индекс по JobId — одно принятое системой предложение на Job
        // (гонку двух запросов анализа закрывает ограничение БД).
        modelBuilder.Entity<JobSuggestionEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.JobId).IsUnique();
            entity.Property(e => e.Action).HasConversion<string>().HasMaxLength(64);
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(e => e.Reason).IsRequired().HasMaxLength(2000);
            entity.Property(e => e.EvidenceJson).IsRequired();
            entity.Property(e => e.CreatedCorrelationId).HasMaxLength(256);
        });

        // Уникальный индекс по SuggestionId — первое решение оператора окончательно
        // и защищает от конкурентной записи противоположного решения.
        modelBuilder.Entity<JobSuggestionDecisionEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.SuggestionId).IsUnique();
            entity.Property(e => e.Decision).HasConversion<string>().HasMaxLength(16);
            entity.Property(e => e.Comment).IsRequired().HasMaxLength(1000);
        });

        // Seed predefined users with roles
        const string adminPassword = "Admin@123";
        using var adminHmac = new HMACSHA512();
        var adminSalt = adminHmac.Key;
        var adminHash = adminHmac.ComputeHash(Encoding.UTF8.GetBytes(adminPassword));
        var adminPasswordHash = Convert.ToBase64String(adminSalt.Concat(adminHash).ToArray());

        const string viewerPassword = "Viewer@123";
        using var viewerHmac = new HMACSHA512();
        var viewerSalt = viewerHmac.Key;
        var viewerHash = viewerHmac.ComputeHash(Encoding.UTF8.GetBytes(viewerPassword));
        var viewerPasswordHash = Convert.ToBase64String(viewerSalt.Concat(viewerHash).ToArray());

        modelBuilder.Entity<UserEntity>().HasData(
            new UserEntity
            {
                Id = Guid.Parse("A1B2C3D4-E5F6-7890-ABCD-EF1234567890"),
                Username = "admin",
                PasswordHash = adminPasswordHash,
                Role = Role.Administrator
            },
            new UserEntity
            {
                Id = Guid.Parse("B2C3D4E5-F6A7-8901-BCDE-F12345678901"),
                Username = "viewer",
                PasswordHash = viewerPasswordHash,
                Role = Role.Viewer
            }
        );
    }
}
