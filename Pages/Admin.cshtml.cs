using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Cerebro.Data;
using Cerebro.Models;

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

    public int TotalDocuments { get; set; }
    public int TotalQuizzes { get; set; }
    public int TotalAttempts { get; set; }
    public int TotalTokensUsed { get; set; }
    public List<TokenLog> Logs { get; set; } = new();

    public async Task OnGetAsync()
    {
        TotalDocuments = await _db.StudyDocuments.CountAsync();
        TotalQuizzes = await _db.Quizzes.CountAsync();
        TotalAttempts = await _db.QuizAttempts.CountAsync();
        TotalTokensUsed = await _db.TokenLogs.SumAsync(t => (int?)t.PromptTokens) ?? 0;

        Logs = await _db.TokenLogs
            .OrderByDescending(t => t.TimestampUtc)
            .Take(50)
            .ToListAsync();
    }
}