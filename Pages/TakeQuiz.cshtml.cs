using System.Text.Json;
using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Cerebro.Pages;

public class TakeQuizModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly IGradingService _grader;
    private readonly ICurrentUserService _currentUserService;
    private readonly IDocumentAccessService _documentAccess;

    public TakeQuizModel(
        ApplicationDbContext db,
        IGradingService grader,
        ICurrentUserService currentUserService,
        IDocumentAccessService documentAccess)
    {
        _db = db;
        _grader = grader;
        _currentUserService = currentUserService;
        _documentAccess = documentAccess;
    }

    public Quiz? Quiz { get; set; }
    public List<Question> Questions { get; set; } = new();
    public bool IsGraded { get; set; }
    public int CorrectCount { get; set; }
    public decimal ScorePercentage { get; set; }

    [BindProperty] public Dictionary<int, string> Answers { get; set; } = new();
    public Dictionary<int, string> SubmittedAnswers { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext, createGuestIfMissing: false);
        if (string.IsNullOrEmpty(currentUserId))
            return NotFound();

        Quiz = await _documentAccess.GetOwnedQuizAsync(id, currentUserId);

        if (Quiz == null) return NotFound();
        Questions = Quiz.Questions.ToList();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext, createGuestIfMissing: false);
        if (string.IsNullOrEmpty(currentUserId))
            return NotFound();

        Quiz = await _documentAccess.GetOwnedQuizAsync(id, currentUserId);

        if (Quiz == null) return NotFound();
        Questions = Quiz.Questions.ToList();

        // Filter submitted answers strictly to valid question IDs belonging to this quiz
        var validIds = Questions.Select(q => q.Id).ToHashSet();
        SubmittedAnswers = (Answers ?? new())
            .Where(kv => validIds.Contains(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value.Trim().ToUpperInvariant());

        var (correct, pct) = _grader.Grade(Questions, SubmittedAnswers);
        CorrectCount = correct;
        ScorePercentage = pct;

        _db.QuizAttempts.Add(new QuizAttempt
        {
            QuizId = Quiz.Id,
            StudentId = currentUserId,
            TotalQuestions = (byte)Questions.Count,
            CorrectAnswers = correct,
            ScorePercentage = pct,
            SubmittedAnswersJson = JsonSerializer.Serialize(SubmittedAnswers),
            CompletedAtUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        IsGraded = true;
        return Page();
    }
}
