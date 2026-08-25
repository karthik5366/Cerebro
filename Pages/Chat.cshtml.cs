using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Cerebro.Models;
using Cerebro.Services;

namespace Cerebro.Pages;

// Enforces AntiForgery tokens on AJAX requests
[ValidateAntiForgeryToken]
public class ChatModel : PageModel
{
    private readonly IDocumentAccessService _documentAccess;
    private readonly IAiQuizService _aiService;
    private readonly ICurrentUserService _currentUserService;

    public ChatModel(
        IDocumentAccessService documentAccess,
        IAiQuizService aiService,
        ICurrentUserService currentUserService)
    {
        _documentAccess = documentAccess;
        _aiService = aiService;
        _currentUserService = currentUserService;
    }

    public StudyDocument? Document { get; set; }

    public class ChatRequest
    {
        public string Message { get; set; } = string.Empty;
    }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);
        Document = await _documentAccess.GetOwnedDocumentAsync(id, currentUserId);
        if (Document == null) return NotFound();
        return Page();
    }

    public async Task<IActionResult> OnPostSendMessageAsync(int id, [FromBody] ChatRequest req)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);
        var doc = await _documentAccess.GetOwnedDocumentAsync(id, currentUserId);
        if (doc == null)
            return new JsonResult(new { success = false, error = "Unauthorized or document not found." });

        if (string.IsNullOrWhiteSpace(req.Message))
        {
            return new JsonResult(new { success = false, error = "Message cannot be empty." });
        }

        var (success, reply, err) = await _aiService.ChatWithNotesAsync(doc.ExtractedText, req.Message);
        return new JsonResult(new { success, reply, error = err });
    }
}