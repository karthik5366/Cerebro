using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Options;
using Cerebro.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Cerebro.Pages;

// Enforces AntiForgery tokens on AJAX requests
[ValidateAntiForgeryToken]
public class ChatModel : PageModel
{
    public const int MaxMessageLength = 4000;

    private readonly ApplicationDbContext _db;
    private readonly IDocumentAccessService _documentAccess;
    private readonly IAiQuizService _aiService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IQuizRateLimitService _rateLimiter;
    private readonly AiServiceOptions _aiOptions;

    public ChatModel(
        ApplicationDbContext db,
        IDocumentAccessService documentAccess,
        IAiQuizService aiService,
        ICurrentUserService currentUserService,
        IQuizRateLimitService rateLimiter,
        IOptions<AiServiceOptions> aiOptions)
    {
        _db = db;
        _documentAccess = documentAccess;
        _aiService = aiService;
        _currentUserService = currentUserService;
        _rateLimiter = rateLimiter;
        _aiOptions = aiOptions.Value;
    }

    public StudyDocument? Document { get; set; }

    public sealed class ChatRequest
    {
        public string? Message { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext, createGuestIfMissing: false);
        if (string.IsNullOrEmpty(currentUserId))
            return NotFound();

        Document = await _documentAccess.GetOwnedDocumentAsync(id, currentUserId);
        if (Document == null) return NotFound();
        return Page();
    }

    public async Task<IActionResult> OnPostSendMessageAsync(int id, [FromBody] ChatRequest? req)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext, createGuestIfMissing: false);
        if (string.IsNullOrEmpty(currentUserId))
            return NotFound(new { success = false, error = "Unauthorized or document not found." });

        var doc = await _documentAccess.GetOwnedDocumentAsync(id, currentUserId);
        if (doc == null)
            return NotFound(new { success = false, error = "Unauthorized or document not found." });

        if (req == null || string.IsNullOrWhiteSpace(req.Message))
            return BadRequest(new { success = false, error = "Message cannot be empty." });

        var trimmed = req.Message.Trim();
        if (trimmed.Length > MaxMessageLength)
            return BadRequest(new { success = false, error = $"Message exceeds the maximum length of {MaxMessageLength} characters." });

        var cooldown = TimeSpan.FromSeconds(_aiOptions.ChatCooldownSeconds);
        if (!_rateLimiter.TryAcquire(currentUserId, "chat", cooldown, out var retryAfterSeconds, out var rateMessage))
        {
            Response.Headers.RetryAfter = retryAfterSeconds.ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests, new { success = false, error = rateMessage });
        }

        var (success, reply, promptTokens, completionTokens, modelUsed, err) =
            await _aiService.ChatWithNotesAsync(doc.ExtractedText, trimmed, HttpContext.RequestAborted);

        if (success && (promptTokens > 0 || completionTokens > 0))
        {
            _db.TokenLogs.Add(new TokenLog
            {
                UserId = currentUserId,
                ModelName = string.IsNullOrWhiteSpace(modelUsed) ? _aiOptions.ModelId : modelUsed[..Math.Min(100, modelUsed.Length)],
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens,
                TimestampUtc = DateTime.UtcNow
            });
            await _db.SaveChangesAsync(HttpContext.RequestAborted);
        }

        if (!success)
            return StatusCode(StatusCodes.Status502BadGateway, new { success = false, error = err });

        return new JsonResult(new { success = true, reply, error = string.Empty });
    }
}
