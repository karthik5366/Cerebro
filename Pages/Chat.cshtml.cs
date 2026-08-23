using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Services;

namespace Cerebro.Pages;

[IgnoreAntiforgeryToken(Order = 1001)]
public class ChatModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly IAiQuizService _aiService;

    public ChatModel(ApplicationDbContext db, IAiQuizService aiService)
    {
        _db = db;
        _aiService = aiService;
    }

    public StudyDocument? Document { get; set; }

    public class ChatRequest
    {
        public string Message { get; set; } = string.Empty;
    }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Document = await _db.StudyDocuments.FindAsync(id);
        if (Document == null) return NotFound();
        return Page();
    }

    // AJAX Endpoint: Returns JSON with clean markdown reply
    public async Task<IActionResult> OnPostSendMessageAsync(int id, [FromBody] ChatRequest req)
    {
        var doc = await _db.StudyDocuments.FindAsync(id);
        if (doc == null)
        {
            return new JsonResult(new { success = false, error = "Study document not found in session." });
        }

        if (string.IsNullOrWhiteSpace(req.Message))
        {
            return new JsonResult(new { success = false, error = "Message cannot be empty." });
        }

        var (success, reply, err) = await _aiService.ChatWithNotesAsync(doc.ExtractedText, req.Message);

        return new JsonResult(new { success, reply, error = err });
    }
}