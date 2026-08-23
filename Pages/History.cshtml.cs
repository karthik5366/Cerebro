using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Cerebro.Data;
using Cerebro.Models;

namespace Cerebro.Pages;

public class HistoryModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public HistoryModel(ApplicationDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public List<QuizAttempt> Attempts { get; set; } = new();
    public List<Quiz> SavedQuizzes { get; set; } = new();
    public bool IsGuest { get; set; }

    [TempData] public string? Message { get; set; }

    public async Task OnGetAsync()
    {
        string currentUserId;

        if (User.Identity?.IsAuthenticated == true)
        {
            currentUserId = _userManager.GetUserId(User) ?? "";
            IsGuest = false;
        }
        else
        {
            currentUserId = HttpContext.Session.GetString("GuestSessionId") ?? "";
            IsGuest = true;
        }

        if (string.IsNullOrEmpty(currentUserId))
        {
            Attempts = new List<QuizAttempt>();
            SavedQuizzes = new List<Quiz>();
            return;
        }

        // STRICT FILTER: Only loads data belonging to THIS exact user or session (Zero leakage)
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

    public async Task<IActionResult> OnPostDeleteAttemptAsync(int id)
    {
        var attempt = await _db.QuizAttempts.FindAsync(id);
        if (attempt != null)
        {
            _db.QuizAttempts.Remove(attempt);
            await _db.SaveChangesAsync();
            Message = "Attempt record successfully deleted.";
        }

        return RedirectToPage();
    }
}