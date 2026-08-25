using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Services;

namespace Cerebro.Pages;

// Enforces AntiForgery tokens on AJAX requests
[ValidateAntiForgeryToken]
public class ChatModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly IAiQuizService _aiService;
    private readonly ICurrentUserService _currentUserService;

    public ChatModel(
        ApplicationDbContext db,
        IAiQuizService aiService,
        ICurrentUserService currentUserService)
    {
        _db = db;
        _aiService = aiService;
        _currentUserService = currentUserService;
    }

    public StudyDocument? Document { get; set; }

    public class ChatRequest
    {
        public string Message { get; set; } = string.Empty;
    }

    // P0 IDOR Fix: Verifies document belongs to current user
    public async Task<IActionResult> OnGetAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);
        Document = await _db.StudyDocuments.FindAsync(id);

        if (Document == null || Document.UserId != currentUserId)
        {
            return NotFound();
        }

        return Page();
    }

    // P0 IDOR Fix on AJAX Handler
    public async Task<IActionResult> OnPostSendMessageAsync(int id, [FromBody] ChatRequest req)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);
        var doc = await _db.StudyDocuments.FindAsync(id);

        if (doc == null || doc.UserId != currentUserId)
        {
            return new JsonResult(new { success = false, error = "Unauthorized or document not found." });
        }

        if (string.IsNullOrWhiteSpace(req.Message))
        {
            return new JsonResult(new { success = false, error = "Message cannot be empty." });
        }

        var (success, reply, err) = await _aiService.ChatWithNotesAsync(doc.ExtractedText, req.Message);
        return new JsonResult(new { success, reply, error = err });
    }
}