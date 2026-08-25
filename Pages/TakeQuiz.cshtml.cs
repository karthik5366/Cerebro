using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Services;

namespace Cerebro.Pages;

public class TakeQuizModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly IGradingService _grader;
    private readonly ICurrentUserService _currentUserService;

    public TakeQuizModel(
        ApplicationDbContext db,
        IGradingService grader,
        ICurrentUserService currentUserService)
    {
        _db = db;
        _grader = grader;
        _currentUserService = currentUserService;
    }

    public Quiz? Quiz { get; set; }
    public List<Question> Questions { get; set; } = new();
    public bool IsGraded { get; set; }
    public int CorrectCount { get; set; }
    public decimal ScorePercentage { get; set; }

    [BindProperty] public Dictionary<int, string> Answers { get; set; } = new();
    public Dictionary<int, string> SubmittedAnswers { get; set; } = new();

    // P0 IDOR Check: Ensure quiz belongs to the user
    public async Task<IActionResult> OnGetAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);

        Quiz = await _db.Quizzes
            .Include(q => q.Document)
            .Include(q => q.Questions.OrderBy(x => x.OrderIndex))
            .FirstOrDefaultAsync(q => q.Id == id && q.CreatedByUserId == currentUserId);

        if (Quiz == null) return NotFound();
        Questions = Quiz.Questions.ToList();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);

        Quiz = await _db.Quizzes
            .Include(q => q.Document)
            .Include(q => q.Questions.OrderBy(x => x.OrderIndex))
            .FirstOrDefaultAsync(q => q.Id == id && q.CreatedByUserId == currentUserId);

        if (Quiz == null) return NotFound();
        Questions = Quiz.Questions.ToList();

        SubmittedAnswers = Answers ?? new();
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