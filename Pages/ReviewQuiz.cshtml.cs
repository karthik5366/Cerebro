using System.Text.Json;
using Cerebro.Models;
using Cerebro.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Cerebro.Pages;

public class ReviewQuizModel : PageModel
{
    private readonly IDocumentAccessService _documentAccess;
    private readonly ICurrentUserService _currentUserService;

    public ReviewQuizModel(IDocumentAccessService documentAccess, ICurrentUserService currentUserService)
    {
        _documentAccess = documentAccess;
        _currentUserService = currentUserService;
    }

    public QuizAttempt? Attempt { get; set; }
    public List<Question> Questions { get; set; } = new();
    public Dictionary<int, string> SubmittedAnswers { get; set; } = new();

    // P0 IDOR Fix: User can only review THEIR OWN attempts
    public async Task<IActionResult> OnGetAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext, createGuestIfMissing: false);
        if (string.IsNullOrEmpty(currentUserId)) return NotFound();

        Attempt = await _documentAccess.GetOwnedAttemptAsync(id, currentUserId);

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
