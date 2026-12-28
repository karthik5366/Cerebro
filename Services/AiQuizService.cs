using System.Text;
using System.Text.Json;
using Cerebro.Models.Dtos;
using Cerebro.Options;
using Microsoft.Extensions.Options;

namespace Cerebro.Services;

public interface IAiQuizService
{
    Task<(bool Success, AiQuizDto? Quiz, int PromptTokens, int CompletionTokens, string ModelUsed, string ErrorMessage)> GenerateQuizAsync(
        string textContent,
        List<string> imageUris,
        int questionCount = 5,
        string difficulty = "Medium",
        CancellationToken ct = default);

    Task<(bool Success, string Reply, int PromptTokens, int CompletionTokens, string ModelUsed, string ErrorMessage)> ChatWithNotesAsync(
        string notesContext,
        string userMessage,
        CancellationToken ct = default);
}

public sealed class AiQuizService : IAiQuizService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _httpClient;
    private readonly AiServiceOptions _options;
    private readonly ILogger<AiQuizService> _logger;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;

    public AiQuizService(
        HttpClient httpClient,
        IOptions<AiServiceOptions> options,
        ILogger<AiQuizService> logger,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
        _delayAsync = delayAsync ?? Task.Delay;
    }

    public async Task<(bool Success, AiQuizDto? Quiz, int PromptTokens, int CompletionTokens, string ModelUsed, string ErrorMessage)> GenerateQuizAsync(
        string textContent,
        List<string> imageUris,
        int questionCount = 5,
        string difficulty = "Medium",
        CancellationToken ct = default)
    {
        if (!_options.HasValidApiKey())
            return (false, null, 0, 0, string.Empty, "OpenRouter API Key is missing. Configure AiService:ApiKey via user-secrets or environment variables.");

        questionCount = Math.Clamp(questionCount, 5, 25);
        var safeDifficulty = AiPromptBuilder.NormalizeDifficulty(difficulty);
        var systemPrompt = AiPromptBuilder.BuildQuizSystemPrompt(questionCount, safeDifficulty);

        var currentImages = new List<string>(imageUris);
        string currentText = textContent;
        int maxAttempts = Math.Max(1, _options.MaxRetries + 1);

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            string activeModel = currentImages.Count > 0 ? _options.VisionModelId : _options.ModelId;
            object userContent = BuildQuizUserContent(currentText, currentImages);

            var payload = new
            {
                model = activeModel,
                messages = new object[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userContent }
                },
                temperature = 0.3
            };

            try
            {
                using var request = CreateRequest(payload);
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(_options.TimeoutSeconds));
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

                using var response = await _httpClient.SendAsync(request, linkedCts.Token);
                var responseBody = await response.Content.ReadAsStringAsync(linkedCts.Token);

                if (!response.IsSuccessStatusCode)
                {
                    int statusCode = (int)response.StatusCode;
                    _logger.LogWarning(
                        "AI quiz generation returned HTTP {StatusCode} on attempt {Attempt}/{MaxAttempts} using model {Model}",
                        statusCode, attempt, maxAttempts, activeModel);

                    if (statusCode is 401 or 403 or 404)
                        return (false, null, 0, 0, string.Empty, MapProviderStatusError(statusCode));

                    if (attempt < maxAttempts)
                    {
                        if (currentImages.Count > 0 && statusCode == 400)
                        {
                            if (string.IsNullOrWhiteSpace(currentText))
                                return (false, null, 0, 0, string.Empty, MapProviderStatusError(statusCode));

                            currentImages.Clear();
                            currentText += "\n\n[Note: Slide images omitted during fallback. Questions generated from text notes.]";
                        }

                        await _delayAsync(CalculateBackoffDelay(attempt), ct);
                        continue;
                    }

                    return (false, null, 0, 0, string.Empty, MapProviderStatusError(statusCode));
                }

                var (resultText, promptTokens, completionTokens) = ExtractCompletionAndUsage(responseBody);
                var jsonCandidate = StripMarkdownFences(resultText);
                var parsed = JsonSerializer.Deserialize<AiQuizDto>(jsonCandidate, JsonOptions);
                var validated = ValidateAndNormalizeQuiz(parsed, questionCount);

                if (validated != null)
                    return (true, validated, promptTokens, completionTokens, activeModel, string.Empty);

                _logger.LogWarning(
                    "AI quiz response failed validation on attempt {Attempt}/{MaxAttempts} (requested {Count} questions)",
                    attempt, maxAttempts, questionCount);

                if (attempt < maxAttempts)
                    await _delayAsync(CalculateBackoffDelay(attempt), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return (false, null, 0, 0, string.Empty, "Quiz generation was cancelled.");
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("AI quiz generation timed out on attempt {Attempt}/{MaxAttempts}", attempt, maxAttempts);
                if (attempt < maxAttempts)
                {
                    await _delayAsync(CalculateBackoffDelay(attempt), ct);
                    continue;
                }
                return (false, null, 0, 0, string.Empty, "The AI service timed out while generating your quiz. Please retry.");
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "AI quiz response was invalid JSON on attempt {Attempt}/{MaxAttempts}", attempt, maxAttempts);
                if (attempt < maxAttempts)
                    await _delayAsync(CalculateBackoffDelay(attempt), ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during AI quiz generation on attempt {Attempt}/{MaxAttempts}", attempt, maxAttempts);
                if (attempt < maxAttempts)
                {
                    await _delayAsync(CalculateBackoffDelay(attempt), ct);
                    continue;
                }
                return (false, null, 0, 0, string.Empty, "Unable to generate a quiz right now due to an upstream error. Please try again.");
            }
        }

        return (false, null, 0, 0, string.Empty, "AI returned an incomplete or invalid question structure. Please retry.");
    }

    public async Task<(bool Success, string Reply, int PromptTokens, int CompletionTokens, string ModelUsed, string ErrorMessage)> ChatWithNotesAsync(
        string notesContext,
        string userMessage,
        CancellationToken ct = default)
    {
        if (!_options.HasValidApiKey())
            return (false, string.Empty, 0, 0, string.Empty, "OpenRouter API Key is missing. Configure AiService:ApiKey via user-secrets or environment variables.");

        string cleanTextContext = ExtractTextFromPossibleMultimodal(notesContext);
        var safeContext = TruncateSafely(cleanTextContext, 25000);
        var systemPrompt = AiPromptBuilder.BuildChatSystemPrompt();
        var userPrompt = AiPromptBuilder.BuildChatUserPrompt(safeContext, userMessage);

        var payload = new
        {
            model = _options.ModelId,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            },
            temperature = 0.4
        };

        int maxAttempts = Math.Max(1, _options.MaxRetries + 1);

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var request = CreateRequest(payload);
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(_options.TimeoutSeconds));
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

                using var response = await _httpClient.SendAsync(request, linkedCts.Token);
                var responseBody = await response.Content.ReadAsStringAsync(linkedCts.Token);

                if (!response.IsSuccessStatusCode)
                {
                    int statusCode = (int)response.StatusCode;
                    _logger.LogWarning(
                        "AI chat returned HTTP {StatusCode} on attempt {Attempt}/{MaxAttempts} using model {Model}",
                        statusCode, attempt, maxAttempts, _options.ModelId);

                    if (statusCode is 401 or 403 or 404)
                        return (false, string.Empty, 0, 0, string.Empty, MapProviderStatusError(statusCode));

                    if (attempt < maxAttempts)
                    {
                        await _delayAsync(CalculateBackoffDelay(attempt), ct);
                        continue;
                    }

                    return (false, string.Empty, 0, 0, string.Empty, MapProviderStatusError(statusCode));
                }

                var (reply, promptTokens, completionTokens) = ExtractCompletionAndUsage(responseBody);
                return (true, reply.Trim(), promptTokens, completionTokens, _options.ModelId, string.Empty);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return (false, string.Empty, 0, 0, string.Empty, "Chat request was cancelled.");
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("AI chat timed out on attempt {Attempt}/{MaxAttempts}", attempt, maxAttempts);
                if (attempt < maxAttempts)
                {
                    await _delayAsync(CalculateBackoffDelay(attempt), ct);
                    continue;
                }
                return (false, string.Empty, 0, 0, string.Empty, "The request timed out. Please try asking a more specific question.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during AI chat on attempt {Attempt}/{MaxAttempts}", attempt, maxAttempts);
                if (attempt < maxAttempts)
                {
                    await _delayAsync(CalculateBackoffDelay(attempt), ct);
                    continue;
                }
                return (false, string.Empty, 0, 0, string.Empty, "Chat service is temporarily unavailable. Please try again.");
            }
        }

        return (false, string.Empty, 0, 0, string.Empty, "Chat service temporarily unavailable.");
    }

    public static AiQuizDto? ValidateAndNormalizeQuiz(AiQuizDto? quiz, int requestedCount)
    {
        if (quiz == null || quiz.Questions == null || quiz.Questions.Count == 0)
            return null;

        var validQuestions = new List<AiQuestionDto>(requestedCount);
        foreach (var q in quiz.Questions)
        {
            if (q == null)
                continue;

            if (string.IsNullOrWhiteSpace(q.QuestionText)
                || string.IsNullOrWhiteSpace(q.OptionA)
                || string.IsNullOrWhiteSpace(q.OptionB)
                || string.IsNullOrWhiteSpace(q.OptionC)
                || string.IsNullOrWhiteSpace(q.OptionD))
            {
                continue;
            }

            var normalizedCorrect = NormalizeCorrectOption(q.CorrectOption);
            if (normalizedCorrect == null)
                continue;

            validQuestions.Add(new AiQuestionDto
            {
                QuestionText = q.QuestionText.Trim(),
                OptionA = q.OptionA.Trim(),
                OptionB = q.OptionB.Trim(),
                OptionC = q.OptionC.Trim(),
                OptionD = q.OptionD.Trim(),
                CorrectOption = normalizedCorrect,
                Explanation = (q.Explanation ?? string.Empty).Trim()
            });
        }

        if (validQuestions.Count < requestedCount)
            return null;

        return new AiQuizDto
        {
            Title = string.IsNullOrWhiteSpace(quiz.Title) ? "Practice Assessment" : quiz.Title.Trim(),
            Questions = validQuestions.Take(requestedCount).ToList()
        };
    }

    public static string? NormalizeCorrectOption(string? rawOption)
    {
        if (string.IsNullOrWhiteSpace(rawOption))
            return null;

        var upper = rawOption.Trim().ToUpperInvariant();
        return upper is "A" or "B" or "C" or "D" ? upper : null;
    }

    public static TimeSpan CalculateBackoffDelay(int attempt)
    {
        var baseMs = 500 * Math.Pow(2, Math.Max(0, attempt - 1));
        var jitterMs = Random.Shared.Next(0, 250);
        return TimeSpan.FromMilliseconds(Math.Min(baseMs + jitterMs, 8000));
    }

    public static string TruncateSafely(string text, int maxChars = 25000)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length <= maxChars)
            return text;

        const string marker = "\n\n[...Notice: Additional material truncated to fit model context window...]";
        int budget = Math.Max(1000, maxChars - marker.Length);
        var slice = text[..budget];
        int lastSentenceEnd = slice.LastIndexOfAny(new[] { '.', '!', '?', '\n' });
        if (lastSentenceEnd < budget / 3)
            lastSentenceEnd = budget;

        return slice[..lastSentenceEnd] + marker;
    }

    public static string StripMarkdownFences(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var result = text.Trim();

        if (result.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
            result = result[7..];
        else if (result.StartsWith("```", StringComparison.OrdinalIgnoreCase))
            result = result[3..];

        if (result.EndsWith("```", StringComparison.OrdinalIgnoreCase))
            result = result[..^3];

        result = result.Trim();

        if (!result.StartsWith('{'))
        {
            var firstBrace = result.IndexOf('{');
            var lastBrace = result.LastIndexOf('}');
            if (firstBrace >= 0 && lastBrace > firstBrace)
                result = result[firstBrace..(lastBrace + 1)].Trim();
        }

        return result;
    }

    private HttpRequestMessage CreateRequest(object payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, _options.Endpoint);
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {_options.ApiKey.Trim()}");
        request.Headers.Add("HTTP-Referer", _options.Referer);
        request.Headers.Add("X-Title", "Cerebro.NET");
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        return request;
    }

    private static object BuildQuizUserContent(string currentText, List<string> currentImages)
    {
        var safeText = TruncateSafely(currentText, 25000);
        var wrappedText = AiPromptBuilder.WrapStudyMaterial(safeText);

        if (currentImages.Count == 0)
            return wrappedText;

        var contentParts = new List<object>();
        if (!string.IsNullOrWhiteSpace(safeText))
            contentParts.Add(new { type = "text", text = wrappedText });

        foreach (var imgUri in currentImages)
            contentParts.Add(new { type = "image_url", image_url = new { url = imgUri } });

        return contentParts.ToArray();
    }

    private static string ExtractTextFromPossibleMultimodal(string notesContext)
    {
        if (string.IsNullOrEmpty(notesContext))
            return string.Empty;

        if (!notesContext.StartsWith(ParsedDocumentBundle.MultimodalPrefix, StringComparison.Ordinal))
            return notesContext;

        try
        {
            var json = notesContext[ParsedDocumentBundle.MultimodalPrefix.Length..];
            using var jsonDoc = JsonDocument.Parse(json);
            if (jsonDoc.RootElement.TryGetProperty("text", out var tProp))
                return tProp.GetString() ?? notesContext;
        }
        catch (JsonException)
        {
            // Fallback to raw content
        }

        return notesContext;
    }

    private static (string Content, int PromptTokens, int CompletionTokens) ExtractCompletionAndUsage(string responseBody)
    {
        using var doc = JsonDocument.Parse(responseBody);
        int promptTokens = 0;
        int completionTokens = 0;

        if (doc.RootElement.TryGetProperty("usage", out var usageEl))
        {
            if (usageEl.TryGetProperty("prompt_tokens", out var pTok) && pTok.TryGetInt32(out var pVal))
                promptTokens = pVal;
            if (usageEl.TryGetProperty("completion_tokens", out var cTok) && cTok.TryGetInt32(out var cVal))
                completionTokens = cVal;
        }

        var content = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;

        return (content, promptTokens, completionTokens);
    }

    private static string MapProviderStatusError(int statusCode) => statusCode switch
    {
        401 or 403 => "AI provider authentication failed. Please verify the configured API key.",
        404 => "The configured AI model or endpoint could not be found.",
        429 => "AI service is currently rate-limited. Please wait a moment and try again.",
        >= 500 => "The AI provider is temporarily unavailable. Please try again shortly.",
        _ => $"AI provider rejected the request (HTTP {statusCode})."
    };
}
