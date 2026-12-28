using Cerebro.Data;
using Microsoft.EntityFrameworkCore;

namespace Cerebro.Services;

public sealed class GuestCleanupService : BackgroundService
{
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan GuestRetention = TimeSpan.FromDays(7);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<GuestCleanupService> _logger;

    public GuestCleanupService(IServiceScopeFactory scopeFactory, ILogger<GuestCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Run once shortly after startup, then periodically
        await RunCleanupSafelyAsync(stoppingToken);

        using var timer = new PeriodicTimer(CleanupInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunCleanupSafelyAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Graceful shutdown
        }
    }

    public static async Task<int> CleanupStaleGuestsAsync(ApplicationDbContext db, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.Subtract(GuestRetention);
        var staleIds = await db.Users
            .AsNoTracking()
            .Where(u => u.Id.StartsWith("guest_") && u.CreatedAtUtc < cutoff)
            .Select(u => u.Id)
            .ToListAsync(ct);

        if (staleIds.Count == 0)
            return 0;

        // FK-safe bulk deletes inside a transaction without loading multi-MB ExtractedText blobs into memory
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.QuizAttempts
            .Where(a => staleIds.Contains(a.StudentId)
                || staleIds.Contains(a.Quiz.CreatedByUserId)
                || staleIds.Contains(a.Quiz.Document.UserId))
            .ExecuteDeleteAsync(ct);
        await db.Quizzes
            .Where(q => staleIds.Contains(q.CreatedByUserId)
                || staleIds.Contains(q.Document.UserId))
            .ExecuteDeleteAsync(ct);
        await db.StudyDocuments.Where(d => staleIds.Contains(d.UserId)).ExecuteDeleteAsync(ct);
        await db.TokenLogs.Where(t => staleIds.Contains(t.UserId)).ExecuteDeleteAsync(ct);
        var deleted = await db.Users.Where(u => staleIds.Contains(u.Id)).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
        return deleted;
    }

    private async Task RunCleanupSafelyAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var deleted = await CleanupStaleGuestsAsync(db, ct);
            if (deleted > 0)
                _logger.LogInformation("Cleaned up {Count} stale guest accounts older than {Days} days", deleted, GuestRetention.TotalDays);
        }
        catch (OperationCanceledException)
        {
            // Graceful shutdown
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Periodic stale guest cleanup failed");
        }
    }
}
