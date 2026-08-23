using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Models.Dtos;
using Cerebro.Services;

namespace Cerebro.Pages;

public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly IDocumentParserService _parser;
    private readonly IAiQuizService _ai;
    private readonly UserManager<ApplicationUser> _userManager;

    public IndexModel(
        ApplicationDbContext db,
        IDocumentParserService parser,
        IAiQuizService ai,
        UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _parser = parser;
        _ai = ai;
        _userManager = userManager;
    }

    [TempData] public string? Message { get; set; }
    [TempData] public bool IsError { get; set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostUploadAndGenerateQuizAsync(
        IList<IFormFile>? documentFiles,
        int questionCount = 5,
        string difficulty = "Medium")
    {
        var currentUserId = await GetCurrentUserIdAsync();

        var (valid, content, contentType, combinedName, sizeKb, err) = await _parser.ParseFilesAsync(documentFiles);
        if (!valid)
        {
            Message = err;
            IsError = true;
            return Page();
        }

        var doc = new StudyDocument
        {
            UserId = currentUserId,
            FileName = combinedName,
            ContentType = contentType,
            FileSizeKB = sizeKb,
            ExtractedText = content,
            UploadedAtUtc = DateTime.UtcNow
        };
        _db.StudyDocuments.Add(doc);
        await _db.SaveChangesAsync();

        var (success, dto, tokens, aiErr) = await _ai.GenerateQuizAsync(doc.ExtractedText, doc.ContentType, questionCount, difficulty);
        if (!success || dto == null)
        {
            Message = aiErr;
            IsError = true;
            return Page();
        }

        var quiz = CreateQuizEntity(doc, dto, currentUserId, tokens);
        _db.Quizzes.Add(quiz);
        _db.TokenLogs.Add(new TokenLog { UserId = currentUserId, ModelName = "openrouter/free", PromptTokens = tokens, TimestampUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        return RedirectToPage("/TakeQuiz", new { id = quiz.Id });
    }

    public async Task<IActionResult> OnPostUploadAndChatAsync(IList<IFormFile>? documentFiles)
    {
        var currentUserId = await GetCurrentUserIdAsync();

        var (valid, content, contentType, combinedName, sizeKb, err) = await _parser.ParseFilesAsync(documentFiles);
        if (!valid)
        {
            Message = err;
            IsError = true;
            return Page();
        }

        var doc = new StudyDocument
        {
            UserId = currentUserId,
            FileName = combinedName,
            ContentType = contentType,
            FileSizeKB = sizeKb,
            ExtractedText = content,
            UploadedAtUtc = DateTime.UtcNow
        };
        _db.StudyDocuments.Add(doc);
        await _db.SaveChangesAsync();

        return RedirectToPage("/Chat", new { id = doc.Id });
    }

    public async Task<IActionResult> OnPostPasteAndGenerateQuizAsync(
        string? pastedTitle,
        string? pastedContent,
        int questionCount = 5,
        string difficulty = "Medium")
    {
        var currentUserId = await GetCurrentUserIdAsync();

        var (valid, text, err) = _parser.ParsePastedText(pastedContent);
        if (!valid)
        {
            Message = err;
            IsError = true;
            return Page();
        }

        var title = string.IsNullOrWhiteSpace(pastedTitle) ? "Pasted Notes" : pastedTitle.Trim();
        var doc = new StudyDocument
        {
            UserId = currentUserId,
            FileName = $"{title}.txt",
            ContentType = "text/plain",
            FileSizeKB = (int)(text.Length / 1024) + 1,
            ExtractedText = text,
            UploadedAtUtc = DateTime.UtcNow
        };
        _db.StudyDocuments.Add(doc);
        await _db.SaveChangesAsync();

        var (success, dto, tokens, aiErr) = await _ai.GenerateQuizAsync(doc.ExtractedText, doc.ContentType, questionCount, difficulty);
        if (!success || dto == null)
        {
            Message = aiErr;
            IsError = true;
            return Page();
        }

        var quiz = CreateQuizEntity(doc, dto, currentUserId, tokens);
        _db.Quizzes.Add(quiz);
        _db.TokenLogs.Add(new TokenLog { UserId = currentUserId, ModelName = "openrouter/free", PromptTokens = tokens, TimestampUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        return RedirectToPage("/TakeQuiz", new { id = quiz.Id });
    }

    public async Task<IActionResult> OnPostPasteAndChatAsync(string? pastedTitle, string? pastedContent)
    {
        var currentUserId = await GetCurrentUserIdAsync();

        var (valid, text, err) = _parser.ParsePastedText(pastedContent);
        if (!valid)
        {
            Message = err;
            IsError = true;
            return Page();
        }

        var title = string.IsNullOrWhiteSpace(pastedTitle) ? "Pasted Notes" : pastedTitle.Trim();
        var doc = new StudyDocument
        {
            UserId = currentUserId,
            FileName = $"{title}.txt",
            ContentType = "text/plain",
            FileSizeKB = (int)(text.Length / 1024) + 1,
            ExtractedText = text,
            UploadedAtUtc = DateTime.UtcNow
        };
        _db.StudyDocuments.Add(doc);
        await _db.SaveChangesAsync();

        return RedirectToPage("/Chat", new { id = doc.Id });
    }

    private Quiz CreateQuizEntity(StudyDocument doc, AiQuizDto dto, string userId, int tokens)
    {
        var quiz = new Quiz
        {
            DocumentId = doc.Id,
            CreatedByUserId = userId,
            Title = string.IsNullOrWhiteSpace(dto.Title) ? $"Quiz: {doc.FileName}" : dto.Title,
            PromptTokensUsed = tokens,
            CreatedAtUtc = DateTime.UtcNow
        };

        byte idx = 1;
        foreach (var q in dto.Questions)
        {
            quiz.Questions.Add(new Question
            {
                OrderIndex = idx++,
                QuestionText = q.QuestionText,
                OptionA = q.OptionA,
                OptionB = q.OptionB,
                OptionC = q.OptionC,
                OptionD = q.OptionD,
                CorrectOption = q.CorrectOption.ToUpperInvariant(),
                Explanation = q.Explanation
            });
        }

        return quiz;
    }

    // Resolves either real logged-in user ID or an isolated temporary Session Guest ID
    private async Task<string> GetCurrentUserIdAsync()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            var loggedInUserId = _userManager.GetUserId(User);
            if (!string.IsNullOrEmpty(loggedInUserId)) return loggedInUserId;
        }

        var guestId = HttpContext.Session.GetString("GuestSessionId");
        if (string.IsNullOrEmpty(guestId))
        {
            guestId = $"guest_{Guid.NewGuid():N}";
            HttpContext.Session.SetString("GuestSessionId", guestId);
        }

        if (!await _db.Users.AnyAsync(u => u.Id == guestId))
        {
            _db.Users.Add(new ApplicationUser
            {
                Id = guestId,
                UserName = $"{guestId}@guest.local",
                NormalizedUserName = $"{guestId.ToUpper()}@GUEST.LOCAL",
                Email = $"{guestId}@guest.local",
                NormalizedEmail = $"{guestId.ToUpper()}@GUEST.LOCAL",
                EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString()
            });
            await _db.SaveChangesAsync();
        }

        return guestId;
    }
}