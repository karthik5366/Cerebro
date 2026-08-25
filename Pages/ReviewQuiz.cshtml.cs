using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Services;

namespace Cerebro.Pages;

public class ReviewQuizModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly ICurrentUserService _currentUserService;

    public ReviewQuizModel(ApplicationDbContext db, ICurrentUserService currentUserService)
    {
        _db = db;
        _currentUserService = currentUserService;
    }

    public QuizAttempt? Attempt { get; set; }
    public List<Question> Questions { get; set; } = new();
    public Dictionary<int, string> SubmittedAnswers { get; set; } = new();

    // P0 IDOR Fix: User can only review THEIR OWN attempts
    public async Task<IActionResult> OnGetAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);

        Attempt = await _db.QuizAttempts
            .Include(a => a.Quiz)
            .ThenInclude(q => q.Questions.OrderBy(x => x.OrderIndex))
            .FirstOrDefaultAsync(a => a.Id == id && a.StudentId == currentUserId);

        if (Attempt == null) return NotFound();

        Questions = Attempt.Quiz.Questions.ToList();

        try
        {
            SubmittedAnswers = JsonSerializer.Deserialize<Dictionary<int, string>>(Attempt.SubmittedAnswersJson)
                ?? new Dictionary<int, string>();
        }
        catch
        {
            SubmittedAnswers = new Dictionary<int, string>();
        }

        return Page();
    }
}