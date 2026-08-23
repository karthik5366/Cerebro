using Microsoft.AspNetCore.Identity;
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
    private readonly UserManager<ApplicationUser> _userManager;

    public TakeQuizModel(ApplicationDbContext db, IGradingService grader, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _grader = grader;
        _userManager = userManager;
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
        Quiz = await _db.Quizzes
            .Include(q => q.Document)
            .Include(q => q.Questions.OrderBy(x => x.OrderIndex))
            .FirstOrDefaultAsync(q => q.Id == id);

        if (Quiz == null) return NotFound();
        Questions = Quiz.Questions.ToList();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        Quiz = await _db.Quizzes
            .Include(q => q.Document)
            .Include(q => q.Questions.OrderBy(x => x.OrderIndex))
            .FirstOrDefaultAsync(q => q.Id == id);

        if (Quiz == null) return NotFound();
        Questions = Quiz.Questions.ToList();

        SubmittedAnswers = Answers ?? new();
        var (correct, pct) = _grader.Grade(Questions, SubmittedAnswers);
        CorrectCount = correct;
        ScorePercentage = pct;

        string studentId;
        if (User.Identity?.IsAuthenticated == true)
        {
            studentId = _userManager.GetUserId(User) ?? "";
        }
        else
        {
            studentId = HttpContext.Session.GetString("GuestSessionId") ?? "";
            if (string.IsNullOrEmpty(studentId))
            {
                studentId = $"guest_{Guid.NewGuid():N}";
                HttpContext.Session.SetString("GuestSessionId", studentId);
            }
        }

        if (!await _db.Users.AnyAsync(u => u.Id == studentId))
        {
            _db.Users.Add(new ApplicationUser
            {
                Id = studentId,
                UserName = $"{studentId}@guest.local",
                Email = $"{studentId}@guest.local",
                EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString()
            });
            await _db.SaveChangesAsync();
        }

        _db.QuizAttempts.Add(new QuizAttempt
        {
            QuizId = Quiz.Id,
            StudentId = studentId,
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