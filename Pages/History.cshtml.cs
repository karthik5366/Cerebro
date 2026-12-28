using Cerebro.Data;
using Cerebro.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Cerebro.Pages;

public class HistoryModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly ICurrentUserService _currentUserService;
    private readonly IDocumentAccessService _documentAccess;

    public HistoryModel(
        ApplicationDbContext db,
        ICurrentUserService currentUserService,
        IDocumentAccessService documentAccess)
    {
        _db = db;
        _currentUserService = currentUserService;
        _documentAccess = documentAccess;
    }

    public sealed record AttemptSummary(
        int Id,
        int QuizId,
        string QuizTitle,
        byte CorrectAnswers,
        byte TotalQuestions,
        decimal ScorePercentage,
        DateTime CompletedAtUtc);

    public sealed record SavedQuizSummary(
        int Id,
        int DocumentId,
        string Title,
        string DocumentFileName,
        int QuestionCount,
        DateTime CreatedAtUtc);

    public List<AttemptSummary> Attempts { get; set; } = new();
    public List<SavedQuizSummary> SavedQuizzes { get; set; } = new();
    public bool IsGuest { get; set; }

    [TempData] public string? Message { get; set; }

    public async Task OnGetAsync()
    {
        IsGuest = User.Identity?.IsAuthenticated != true;
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext, createGuestIfMissing: false);
        if (string.IsNullOrEmpty(currentUserId))
            return;

        Attempts = await _db.QuizAttempts
            .AsNoTracking()
            .Where(a => a.StudentId == currentUserId)
            .OrderByDescending(a => a.CompletedAtUtc)
            .Select(a => new AttemptSummary(
                a.Id,
                a.QuizId,
                a.Quiz.Title,
                a.CorrectAnswers,
                a.TotalQuestions,
                a.ScorePercentage,
                a.CompletedAtUtc))
            .ToListAsync();

        SavedQuizzes = await _db.Quizzes
            .AsNoTracking()
            .Where(q => q.CreatedByUserId == currentUserId)
            .OrderByDescending(q => q.CreatedAtUtc)
            .Select(q => new SavedQuizSummary(
                q.Id,
                q.DocumentId,
                q.Title,
                q.Document.FileName,
                q.Questions.Count,
                q.CreatedAtUtc))
            .ToListAsync();
    }

    // P0 IDOR Fix: Ensure attempt belongs to user before deleting
    public async Task<IActionResult> OnPostDeleteAttemptAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext, createGuestIfMissing: false);
        var attempt = await _documentAccess.GetOwnedAttemptAsync(id, currentUserId);

        if (attempt != null)
        {
            _db.QuizAttempts.Remove(attempt);
            await _db.SaveChangesAsync();
            Message = "Attempt record successfully deleted.";
        }

        return RedirectToPage();
    }
}
