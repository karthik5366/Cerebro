using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Text.Json;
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
    private readonly ICurrentUserService _currentUserService;

    public IndexModel(
        ApplicationDbContext db,
        IDocumentParserService parser,
        IAiQuizService ai,
        ICurrentUserService currentUserService)
    {
        _db = db;
        _parser = parser;
        _ai = ai;
        _currentUserService = currentUserService;
    }

    [TempData] public string? Message { get; set; }
    [TempData] public bool IsError { get; set; }

    public void OnGet() { }

    // Multi-File Upload -> Generate Custom Quiz
    public async Task<IActionResult> OnPostUploadAndGenerateQuizAsync(
        IList<IFormFile>? documentFiles,
        int questionCount = 5,
        string difficulty = "Medium")
    {
        var (valid, bundle, err) = await _parser.ParseFilesAsync(documentFiles);
        if (!valid) return ReturnError(err);

        return await ProcessAndGenerateQuizAsync(bundle, questionCount, difficulty);
    }

    // Multi-File Upload -> Open Chatbot
    public async Task<IActionResult> OnPostUploadAndChatAsync(IList<IFormFile>? documentFiles)
    {
        var (valid, bundle, err) = await _parser.ParseFilesAsync(documentFiles);
        if (!valid) return ReturnError(err);

        var doc = await SaveDocumentBundleAsync(bundle);
        return RedirectToPage("/Chat", new { id = doc.Id });
    }

    // Pasted Notes -> Generate Quiz
    public async Task<IActionResult> OnPostPasteAndGenerateQuizAsync(
        string? pastedTitle,
        string? pastedContent,
        int questionCount = 5,
        string difficulty = "Medium")
    {
        var (valid, bundle, err) = _parser.ParsePastedText(pastedContent);
        if (!valid) return ReturnError(err);

        bundle.DisplayFileName = string.IsNullOrWhiteSpace(pastedTitle) ? "Pasted Notes" : pastedTitle.Trim();
        return await ProcessAndGenerateQuizAsync(bundle, questionCount, difficulty);
    }

    // Pasted Notes -> Open Chatbot
    public async Task<IActionResult> OnPostPasteAndChatAsync(string? pastedTitle, string? pastedContent)
    {
        var (valid, bundle, err) = _parser.ParsePastedText(pastedContent);
        if (!valid) return ReturnError(err);

        bundle.DisplayFileName = string.IsNullOrWhiteSpace(pastedTitle) ? "Pasted Notes" : pastedTitle.Trim();
        var doc = await SaveDocumentBundleAsync(bundle);
        return RedirectToPage("/Chat", new { id = doc.Id });
    }

    // Unified DRY Generator Pipeline
    private async Task<IActionResult> ProcessAndGenerateQuizAsync(ParsedDocumentBundle bundle, int questionCount, string difficulty)
    {
        var doc = await SaveDocumentBundleAsync(bundle);
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);

        var (success, dto, pTokens, cTokens, aiErr) = await _ai.GenerateQuizAsync(
            bundle.CombinedText,
            bundle.ImageBase64Uris,
            questionCount,
            difficulty);

        if (!success || dto == null)
        {
            return ReturnError(aiErr);
        }

        var quiz = CreateSafeQuizEntity(doc, dto, currentUserId, pTokens, cTokens);
        _db.Quizzes.Add(quiz);
        _db.TokenLogs.Add(new TokenLog
        {
            UserId = currentUserId,
            ModelName = "openrouter/free",
            PromptTokens = pTokens,
            CompletionTokens = cTokens,
            TimestampUtc = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
        return RedirectToPage("/TakeQuiz", new { id = quiz.Id });
    }

    private async Task<StudyDocument> SaveDocumentBundleAsync(ParsedDocumentBundle bundle)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);

        // Serialize image URIs and text together if multimodal
        var storedContent = bundle.ImageBase64Uris.Count > 0
            ? JsonSerializer.Serialize(new { text = bundle.CombinedText, images = bundle.ImageBase64Uris })
            : bundle.CombinedText;

        var doc = new StudyDocument
        {
            UserId = currentUserId,
            FileName = Truncate(bundle.DisplayFileName, 255),
            ContentType = bundle.PrimaryContentType,
            FileSizeKB = bundle.TotalSizeKB,
            ExtractedText = storedContent,
            UploadedAtUtc = DateTime.UtcNow
        };

        _db.StudyDocuments.Add(doc);
        await _db.SaveChangesAsync();
        return doc;
    }

    // DB Truncation Guard to prevent SQL Length Exceptions
    private Quiz CreateSafeQuizEntity(StudyDocument doc, AiQuizDto dto, string userId, int pTokens, int cTokens)
    {
        var quiz = new Quiz
        {
            DocumentId = doc.Id,
            CreatedByUserId = userId,
            Title = Truncate(string.IsNullOrWhiteSpace(dto.Title) ? $"Quiz: {doc.FileName}" : dto.Title, 200),
            ModelUsed = "openrouter/free",
            PromptTokensUsed = pTokens,
            CompletionTokensUsed = cTokens,
            CreatedAtUtc = DateTime.UtcNow
        };

        byte idx = 1;
        foreach (var q in dto.Questions)
        {
            quiz.Questions.Add(new Question
            {
                OrderIndex = idx++,
                QuestionText = Truncate(q.QuestionText, 1000),
                OptionA = Truncate(q.OptionA, 500),
                OptionB = Truncate(q.OptionB, 500),
                OptionC = Truncate(q.OptionC, 500),
                OptionD = Truncate(q.OptionD, 500),
                CorrectOption = Truncate(q.CorrectOption.ToUpperInvariant(), 1),
                Explanation = Truncate(q.Explanation, 1000)
            });
        }

        return quiz;
    }

    private static string Truncate(string? val, int maxLen)
    {
        if (string.IsNullOrEmpty(val)) return string.Empty;
        return val.Length <= maxLen ? val : val[..maxLen];
    }

    private IActionResult ReturnError(string error)
    {
        Message = error;
        IsError = true;
        return Page();
    }
}