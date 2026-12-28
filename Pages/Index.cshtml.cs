using System.Text.Json;
using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Models.Dtos;
using Cerebro.Options;
using Cerebro.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Cerebro.Pages;

[RequestSizeLimit(12_000_000)]
[RequestFormLimits(MultipartBodyLengthLimit = 12_000_000)]
public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly IDocumentParserService _parser;
    private readonly IAiQuizService _ai;
    private readonly ICurrentUserService _currentUserService;
    private readonly IQuizRateLimitService _rateLimiter;
    private readonly AiServiceOptions _aiOptions;

    public IndexModel(
        ApplicationDbContext db,
        IDocumentParserService parser,
        IAiQuizService ai,
        ICurrentUserService currentUserService,
        IQuizRateLimitService rateLimiter,
        IOptions<AiServiceOptions> aiOptions)
    {
        _db = db;
        _parser = parser;
        _ai = ai;
        _currentUserService = currentUserService;
        _rateLimiter = rateLimiter;
        _aiOptions = aiOptions.Value;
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

        return await ProcessAndGenerateQuizAsync(bundle, questionCount, difficulty, HttpContext.RequestAborted);
    }

    // Multi-File Upload -> Open Chatbot
    public async Task<IActionResult> OnPostUploadAndChatAsync(IList<IFormFile>? documentFiles)
    {
        var (valid, bundle, err) = await _parser.ParseFilesAsync(documentFiles);
        if (!valid) return ReturnError(err);

        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);
        var doc = BuildDocumentEntity(bundle, currentUserId);
        _db.StudyDocuments.Add(doc);
        await _db.SaveChangesAsync(HttpContext.RequestAborted);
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

        bundle.DisplayFileName = string.IsNullOrWhiteSpace(pastedTitle)
            ? "Pasted Notes"
            : DocumentParserService.SanitizeFileName(pastedTitle);

        return await ProcessAndGenerateQuizAsync(bundle, questionCount, difficulty, HttpContext.RequestAborted);
    }

    // Pasted Notes -> Open Chatbot
    public async Task<IActionResult> OnPostPasteAndChatAsync(string? pastedTitle, string? pastedContent)
    {
        var (valid, bundle, err) = _parser.ParsePastedText(pastedContent);
        if (!valid) return ReturnError(err);

        bundle.DisplayFileName = string.IsNullOrWhiteSpace(pastedTitle)
            ? "Pasted Notes"
            : DocumentParserService.SanitizeFileName(pastedTitle);

        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);
        var doc = BuildDocumentEntity(bundle, currentUserId);
        _db.StudyDocuments.Add(doc);
        await _db.SaveChangesAsync(HttpContext.RequestAborted);
        return RedirectToPage("/Chat", new { id = doc.Id });
    }

    // Unified atomic generator pipeline: call AI FIRST, persist Doc + Quiz + TokenLog in one SaveChangesAsync
    private async Task<IActionResult> ProcessAndGenerateQuizAsync(
        ParsedDocumentBundle bundle,
        int questionCount,
        string difficulty,
        CancellationToken ct)
    {
        var currentUserId = await _currentUserService.GetCurrentUserIdAsync(User, HttpContext);

        var cooldown = TimeSpan.FromSeconds(_aiOptions.QuizCooldownSeconds);
        if (!_rateLimiter.TryAcquire(currentUserId, "quizgen", cooldown, out _, out var rateMessage))
            return ReturnError(rateMessage);

        var safeDifficulty = AiPromptBuilder.NormalizeDifficulty(difficulty);
        var (success, dto, pTokens, cTokens, modelUsed, aiErr) = await _ai.GenerateQuizAsync(
            bundle.CombinedText,
            bundle.ImageBase64Uris,
            questionCount,
            safeDifficulty,
            ct);

        if (!success || dto == null)
            return ReturnError(aiErr);

        var doc = BuildDocumentEntity(bundle, currentUserId);
        var quiz = CreateSafeQuizEntity(doc, dto, currentUserId, pTokens, cTokens, modelUsed);

        _db.StudyDocuments.Add(doc);
        _db.Quizzes.Add(quiz);
        _db.TokenLogs.Add(new TokenLog
        {
            UserId = currentUserId,
            ModelName = string.IsNullOrWhiteSpace(modelUsed) ? _aiOptions.ModelId : Truncate(modelUsed, 100),
            PromptTokens = pTokens,
            CompletionTokens = cTokens,
            TimestampUtc = DateTime.UtcNow
        });

        await _db.SaveChangesAsync(ct);
        return RedirectToPage("/TakeQuiz", new { id = quiz.Id });
    }

    private static StudyDocument BuildDocumentEntity(ParsedDocumentBundle bundle, string userId)
    {
        var storedContent = bundle.ImageBase64Uris.Count > 0
            ? ParsedDocumentBundle.MultimodalPrefix + JsonSerializer.Serialize(new { text = bundle.CombinedText, images = bundle.ImageBase64Uris })
            : bundle.CombinedText;

        return new StudyDocument
        {
            UserId = userId,
            FileName = Truncate(bundle.DisplayFileName, 255),
            ContentType = bundle.PrimaryContentType,
            FileSizeKB = bundle.TotalSizeKB,
            ExtractedText = storedContent,
            UploadedAtUtc = DateTime.UtcNow
        };
    }

    // DB Truncation & Null-Safety Guard to prevent SQL Length / NullRef exceptions
    private static Quiz CreateSafeQuizEntity(StudyDocument doc, AiQuizDto dto, string userId, int pTokens, int cTokens, string modelUsed)
    {
        var quiz = new Quiz
        {
            Document = doc,
            CreatedByUserId = userId,
            Title = Truncate(string.IsNullOrWhiteSpace(dto.Title) ? $"Quiz: {doc.FileName}" : dto.Title, 200),
            ModelUsed = string.IsNullOrWhiteSpace(modelUsed) ? "openrouter/free" : Truncate(modelUsed, 100),
            PromptTokensUsed = pTokens,
            CompletionTokensUsed = cTokens,
            CreatedAtUtc = DateTime.UtcNow
        };

        byte idx = 1;
        foreach (var q in dto.Questions ?? new List<AiQuestionDto>())
        {
            if (q == null)
                continue;

            var correctOpt = AiQuizService.NormalizeCorrectOption(q.CorrectOption);
            if (correctOpt == null)
                continue;

            quiz.Questions.Add(new Question
            {
                OrderIndex = idx++,
                QuestionText = Truncate(q.QuestionText, 1000),
                OptionA = Truncate(q.OptionA, 500),
                OptionB = Truncate(q.OptionB, 500),
                OptionC = Truncate(q.OptionC, 500),
                OptionD = Truncate(q.OptionD, 500),
                CorrectOption = correctOpt,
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
