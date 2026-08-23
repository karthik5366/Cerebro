using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Cerebro.Data;
using Cerebro.Models;

namespace Cerebro.Pages;

public class ReviewQuizModel : PageModel
{
    private readonly ApplicationDbContext _db;

    public ReviewQuizModel(ApplicationDbContext db)
    {
        _db = db;
    }

    public QuizAttempt? Attempt { get; set; }
    public List<Question> Questions { get; set; } = new();
    public Dictionary<int, string> SubmittedAnswers { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Attempt = await _db.QuizAttempts
            .Include(a => a.Quiz)
            .ThenInclude(q => q.Questions.OrderBy(x => x.OrderIndex))
            .FirstOrDefaultAsync(a => a.Id == id);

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