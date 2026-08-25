using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Services;

namespace Cerebro.Pages;

public class HistoryModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly ICurrentUserService _currentUserService;

    public HistoryModel(ApplicationDbContext db, ICurrentUserService currentUserService)
    {
        _db = db;
        _currentUserService = currentUserService;
    }

    public List<QuizAttempt> Attempts { get; set; } = new();
    public List<Quiz> SavedQuizzes { get; set; } = new();
    public bool IsGuest { get; set; }

    [TempData] public string? Message { get; set; }

    public async Task OnGetAsync()
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);
        IsGuest = !User.Identity?.IsAuthenticated == true;

        Attempts = await _db.QuizAttempts
            .Include(a => a.Quiz)
            .ThenInclude(q => q.Document)
            .Where(a => a.StudentId == currentUserId)
            .OrderByDescending(a => a.CompletedAtUtc)
            .ToListAsync();

        SavedQuizzes = await _db.Quizzes
            .Include(q => q.Document)
            .Include(q => q.Questions)
            .Where(q => q.CreatedByUserId == currentUserId)
            .OrderByDescending(q => q.CreatedAtUtc)
            .ToListAsync();
    }

    // P0 IDOR Fix: Ensure attempt belongs to user before deleting
    public async Task<IActionResult> OnPostDeleteAttemptAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);
        var attempt = await _db.QuizAttempts.FindAsync(id);

        if (attempt != null && attempt.StudentId == currentUserId)
        {
            _db.QuizAttempts.Remove(attempt);
            await _db.SaveChangesAsync();
            Message = "Attempt record successfully deleted.";
        }

        return RedirectToPage();
    }
}