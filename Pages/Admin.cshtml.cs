using Cerebro.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Cerebro.Pages;

// Only authenticated users with the "Admin" role can access this page
[Authorize(Roles = "Admin")]
public class AdminModel : PageModel
{
    private readonly ApplicationDbContext _db;

    public AdminModel(ApplicationDbContext db)
    {
        _db = db;
    }

    public sealed record TokenLogSummary(
        DateTime TimestampUtc,
        string UserId,
        string ModelName,
        int PromptTokens,
        int CompletionTokens);

    public int TotalDocuments { get; set; }
    public int TotalQuizzes { get; set; }
    public int TotalAttempts { get; set; }
    public long TotalPromptTokens { get; set; }
    public long TotalCompletionTokens { get; set; }
    public long TotalTokensUsed => TotalPromptTokens + TotalCompletionTokens;
    public List<TokenLogSummary> Logs { get; set; } = new();

    public async Task OnGetAsync()
    {
        TotalDocuments = await _db.StudyDocuments.AsNoTracking().CountAsync();
        TotalQuizzes = await _db.Quizzes.AsNoTracking().CountAsync();
        TotalAttempts = await _db.QuizAttempts.AsNoTracking().CountAsync();
        TotalPromptTokens = await _db.TokenLogs.AsNoTracking().SumAsync(t => (long?)t.PromptTokens) ?? 0L;
        TotalCompletionTokens = await _db.TokenLogs.AsNoTracking().SumAsync(t => (long?)t.CompletionTokens) ?? 0L;

        Logs = await _db.TokenLogs
            .AsNoTracking()
            .OrderByDescending(t => t.TimestampUtc)
            .Take(50)
            .Select(t => new TokenLogSummary(
                t.TimestampUtc,
                t.UserId,
                t.ModelName,
                t.PromptTokens,
                t.CompletionTokens))
            .ToListAsync();
    }
}
