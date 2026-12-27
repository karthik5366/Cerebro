using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using UglyToad.PdfPig;
using Cerebro.Models;
using Cerebro.Models.Dtos;

namespace Cerebro.Services;

public class ParsedDocumentBundle
{
    public const string MultimodalPrefix = "[CEREBRO_MULTIMODAL_V1]";
    public string CombinedText { get; set; } = string.Empty;
    public List<string> ImageBase64Uris { get; set; } = new();
    public string PrimaryContentType { get; set; } = "text/plain";
    public string DisplayFileName { get; set; } = string.Empty;
    public int TotalSizeKB { get; set; }
}

public interface IDocumentParserService
{
    Task<(bool IsValid, ParsedDocumentBundle Bundle, string ErrorMessage)> ParseFilesAsync(IList<IFormFile>? files);
    (bool IsValid, ParsedDocumentBundle Bundle, string ErrorMessage) ParsePastedText(string? rawText);
}

public class DocumentParserService : IDocumentParserService
{
    private const long MaxTotalFileSize = 10 * 1024 * 1024; // 10 MB aggregate limit
    private const int MaxFileCount = 5;
    private static readonly string[] AllowedTextExts = { ".txt", ".pdf", ".docx" };
    private static readonly string[] AllowedImageExts = { ".png", ".jpg", ".jpeg", ".webp", ".gif" };

    public async Task<(bool IsValid, ParsedDocumentBundle Bundle, string ErrorMessage)> ParseFilesAsync(IList<IFormFile>? files)
    {
        var bundle = new ParsedDocumentBundle();

        if (files == null || files.Count == 0)
            return (false, bundle, "Please select at least one file to upload.");

        if (files.Count > MaxFileCount)
            return (false, bundle, $"You can upload a maximum of {MaxFileCount} files per study session.");

        long totalBytes = files.Sum(f => f.Length);
        if (totalBytes > MaxTotalFileSize)
            return (false, bundle, "Combined file size exceeds the 10 MB limit.");

        var textBuilder = new StringBuilder();
        var fileNames = new List<string>();

        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();

            if (!AllowedTextExts.Contains(ext) && !AllowedImageExts.Contains(ext))
            {
                return (false, bundle, $"Unsupported file type for '{file.FileName}'. Allowed: .txt, .pdf, .docx, .png, .jpg, .jpeg, .webp, .gif");
            }

            fileNames.Add(file.FileName);

            try
            {
                string fileContent = "";

                if (ext == ".txt")
                {
                    using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
                    fileContent = await reader.ReadToEndAsync();
                }
                else if (ext == ".pdf")
                {
                    using var ms = new MemoryStream();
                    await file.CopyToAsync(ms);
                    using var pdf = PdfDocument.Open(ms.ToArray());
                    var sb = new StringBuilder();
                    foreach (var page in pdf.GetPages()) sb.AppendLine(page.Text);
                    fileContent = sb.ToString();
                }
                else if (ext == ".docx")
                {
                    using var ms = new MemoryStream();
                    await file.CopyToAsync(ms);
                    using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
                    var entry = zip.GetEntry("word/document.xml");
                    if (entry != null)
                    {
                        using var entryStream = entry.Open();
                        var xDoc = XDocument.Load(entryStream);
                        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                        var texts = xDoc.Descendants(w + "t").Select(t => t.Value);
                        fileContent = string.Join(" ", texts);
                    }
                }
                else if (AllowedImageExts.Contains(ext))
                {
                    var mime = ext switch
                    {
                        ".png" => "image/png",
                        ".webp" => "image/webp",
                        ".gif" => "image/gif",
                        _ => "image/jpeg"
                    };

                    using var ms = new MemoryStream();
                    await file.CopyToAsync(ms);
                    var base64 = Convert.ToBase64String(ms.ToArray());
                    bundle.ImageBase64Uris.Add($"data:{mime};base64,{base64}");
                }

                if (!string.IsNullOrWhiteSpace(fileContent))
                {
                    textBuilder.AppendLine($"\n\n==========================================");
                    textBuilder.AppendLine($"=== ATTACHED FILE #{i + 1}: {file.FileName} ===");
                    textBuilder.AppendLine($"==========================================");
                    textBuilder.AppendLine(fileContent.Trim());
                }
            }
            catch (Exception)
            {
                return (false, bundle, $"Failed to parse '{file.FileName}'. File may be corrupt or encrypted.");
            }
        }

        bundle.CombinedText = textBuilder.ToString().Trim();
        bundle.TotalSizeKB = (int)(totalBytes / 1024);
        bundle.DisplayFileName = fileNames.Count == 1 ? fileNames[0] : $"{fileNames[0]} + {fileNames.Count - 1} other files";
        bundle.PrimaryContentType = bundle.ImageBase64Uris.Count > 0 ? "multipart/vision" : "text/plain";

        if (string.IsNullOrWhiteSpace(bundle.CombinedText) && bundle.ImageBase64Uris.Count == 0)
        {
            return (false, bundle, "No readable text or images found in uploaded files.");
        }

        return (true, bundle, "");
    }

    public (bool IsValid, ParsedDocumentBundle Bundle, string ErrorMessage) ParsePastedText(string? rawText)
    {
        var bundle = new ParsedDocumentBundle();
        if (string.IsNullOrWhiteSpace(rawText) || rawText.Trim().Length < 20)
            return (false, bundle, "Please paste at least 20 characters of study notes.");

        if (Encoding.UTF8.GetByteCount(rawText) > 10 * 1024 * 1024)
            return (false, bundle, "Pasted notes exceed the 10 MB limit. Please shorten your notes or upload files instead.");

        bundle.CombinedText = rawText.Trim();
        bundle.PrimaryContentType = "text/plain";
        bundle.TotalSizeKB = (int)(bundle.CombinedText.Length / 1024) + 1;
        return (true, bundle, "");
    }
}

public interface IAiQuizService
{
    Task<(bool Success, AiQuizDto? Quiz, int PromptTokens, int CompletionTokens, string ModelUsed, string ErrorMessage)> GenerateQuizAsync(
        string textContent,
        List<string> imageUris,
        int questionCount = 5,
        string difficulty = "Medium",
        CancellationToken ct = default);

    Task<(bool Success, string Reply, string ErrorMessage)> ChatWithNotesAsync(
        string notesContext,
        string userMessage,
        CancellationToken ct = default);
}

public class AiQuizService : IAiQuizService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public AiQuizService(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;
    }

    public async Task<(bool Success, AiQuizDto? Quiz, int PromptTokens, int CompletionTokens, string ModelUsed, string ErrorMessage)> GenerateQuizAsync(
        string textContent,
        List<string> imageUris,
        int questionCount = 5,
        string difficulty = "Medium",
        CancellationToken ct = default)
    {
        var apiKey = _configuration["AiService:ApiKey"]?.Trim();
        var endpoint = _configuration["AiService:Endpoint"] ?? "https://openrouter.ai/api/v1/chat/completions";
        string configuredModel = _configuration["AiService:ModelId"] ?? "openrouter/free";
        string? fallbackVisionModel = _configuration["AiService:VisionModelId"];
        if (string.IsNullOrWhiteSpace(fallbackVisionModel))
            fallbackVisionModel = "meta-llama/llama-3.2-11b-vision-instruct:free";

        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Contains("YOUR_OPENROUTER") || apiKey.Contains("PASTE_"))
            return (false, null, 0, 0, "", "OpenRouter API Key is missing. Please set it using: dotnet user-secrets set \"AiService:ApiKey\" \"your_key\"");

        questionCount = Math.Clamp(questionCount, 5, 25);

        var systemPrompt = $@"
You are an expert tutor. Analyze the provided study material and generate exactly {questionCount} multiple choice questions.
Difficulty Level: {difficulty}.

CRITICAL INSTRUCTION:
If multiple files or sources are provided (indicated by === ATTACHED FILE === headers), you MUST distribute questions across ALL provided files proportionally.

STRICT RULES:
1. Return ONLY a valid JSON object matching the schema below.
2. Do NOT output markdown wraps (no ```json or ```).
3. Each question must have exactly 4 options: optionA, optionB, optionC, optionD.
4. correctOption must be exactly one letter: 'A', 'B', 'C', or 'D'.
5. explanation must be a clear pedagogical rationale.

SCHEMA:
{{
  ""title"": ""Assessment Title"",
  ""questions"": [
    {{
      ""questionText"": ""Question string"",
      ""optionA"": ""Choice A"",
      ""optionB"": ""Choice B"",
      ""optionC"": ""Choice C"",
      ""optionD"": ""Choice D"",
      ""correctOption"": ""A"",
      ""explanation"": ""Reasoning""
    }}
  ]
}}";

        var currentImages = new List<string>(imageUris);
        string currentText = textContent;

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            string activeModel = (currentImages.Count > 0) ? fallbackVisionModel : configuredModel;

            object userContent;
            if (currentImages.Count > 0)
            {
                var contentParts = new List<object>();
                if (!string.IsNullOrWhiteSpace(currentText))
                {
                    var safeText = TruncateSafely(currentText, 25000);
                    contentParts.Add(new { type = "text", text = $"Study Material Context:\n{safeText}" });
                }
                foreach (var imgUri in currentImages)
                    contentParts.Add(new { type = "image_url", image_url = new { url = imgUri } });
                userContent = contentParts.ToArray();
            }
            else
            {
                var safeText = TruncateSafely(currentText, 25000);
                userContent = $"Study Material Context:\n{safeText}";
            }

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
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {apiKey}");
                request.Headers.Add("HTTP-Referer", "http://localhost:5000");
                request.Headers.Add("X-Title", "Cerebro.NET");
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

                var response = await _httpClient.SendAsync(request, linkedCts.Token);
                var responseBody = await response.Content.ReadAsStringAsync(linkedCts.Token);

                if (!response.IsSuccessStatusCode)
                {
                    int statusCode = (int)response.StatusCode;
                    if (statusCode == 401 || statusCode == 403 || statusCode == 404)
                        return (false, null, 0, 0, "", $"AI Provider Error ({statusCode}): {responseBody}");

                    if (attempt == 1)
                    {
                        if (currentImages.Count > 0 && statusCode == 400)
                        {
                            currentImages.Clear();
                            currentText += "\n\n[Note: Slide images omitted during fallback. Questions generated from text notes.]";
                        }
                        await Task.Delay(1500, ct);
                        continue;
                    }

                    return (false, null, 0, 0, "", $"AI Provider Error ({response.StatusCode}): {responseBody}");
                }

                using var doc = JsonDocument.Parse(responseBody);
                int promptTokens = 0, completionTokens = 0;
                if (doc.RootElement.TryGetProperty("usage", out var usageEl))
                {
                    if (usageEl.TryGetProperty("prompt_tokens", out var pTok)) promptTokens = pTok.GetInt32();
                    if (usageEl.TryGetProperty("completion_tokens", out var cTok)) completionTokens = cTok.GetInt32();
                }

                var resultText = doc.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("message")
                    .GetProperty("content")
                    .GetString() ?? "";

                resultText = StripMarkdownFences(resultText);

                var quiz = JsonSerializer.Deserialize<AiQuizDto>(resultText, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (quiz != null && quiz.Questions.Count >= Math.Min(questionCount, 5))
                    return (true, quiz, promptTokens, completionTokens, activeModel, "");

                if (attempt == 1)
                {
                    await Task.Delay(1500, ct);
                    continue;
                }
            }
            catch (Exception ex)
            {
                if (attempt == 1)
                {
                    await Task.Delay(1500, ct);
                    continue;
                }
                return (false, null, 0, 0, "", $"AI Generation Error: {ex.Message}");
            }
        }

        return (false, null, 0, 0, "", "AI returned an incomplete question structure. Please retry.");
    }

    public async Task<(bool Success, string Reply, string ErrorMessage)> ChatWithNotesAsync(
        string notesContext,
        string userMessage,
        CancellationToken ct = default)
    {
        var apiKey = _configuration["AiService:ApiKey"]?.Trim();
        var endpoint = _configuration["AiService:Endpoint"] ?? "https://openrouter.ai/api/v1/chat/completions";
        var modelId = _configuration["AiService:ModelId"] ?? "openrouter/free";

        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Contains("YOUR_OPENROUTER") || apiKey.Contains("PASTE_"))
            return (false, "", "OpenRouter API Key is missing. Please set it using: dotnet user-secrets set \"AiService:ApiKey\" \"your_key\"");

        string cleanTextContext = notesContext;
        try
        {
            if (notesContext.StartsWith(ParsedDocumentBundle.MultimodalPrefix, StringComparison.Ordinal))
            {
                var json = notesContext[ParsedDocumentBundle.MultimodalPrefix.Length..];
                using var jsonDoc = JsonDocument.Parse(json);
                if (jsonDoc.RootElement.TryGetProperty("text", out var tProp))
                    cleanTextContext = tProp.GetString() ?? notesContext;
            }
        }
        catch { /* Fallback to raw content */ }

        var safeContext = TruncateSafely(cleanTextContext, 25000);

        var systemPrompt = @"
        You are Cerebro, an expert AI Study Companion. 
        Answer the student's questions concisely and clearly based strictly on their provided study material.
        If the student uploaded multiple files (separated by === ATTACHED FILE === headers), you have access to ALL of them. 
        If asked for summaries, use bullet points and bold key concepts.
        If asked to explain a topic, use helpful analogies. Keep responses direct and low on conversational fluff.";

        var payload = new
        {
            model = modelId,
            messages = new[]
            {
                new { role = "system", content = $"{systemPrompt}\n\n=== Course Material Context ===\n{safeContext}" },
                new { role = "user", content = userMessage }
            },
            temperature = 0.4
        };

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {apiKey}");
                request.Headers.Add("HTTP-Referer", "http://localhost:5000");
                request.Headers.Add("X-Title", "Cerebro.NET");
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

                var response = await _httpClient.SendAsync(request, linkedCts.Token);
                var responseBody = await response.Content.ReadAsStringAsync(linkedCts.Token);

                if (!response.IsSuccessStatusCode)
                {
                    int statusCode = (int)response.StatusCode;

                    if (statusCode == 401 || statusCode == 403 || statusCode == 404)
                    {
                        return (false, "", $"AI Error ({statusCode}): {responseBody}");
                    }

                    if (attempt == 1)
                    {
                        await Task.Delay(1500, ct);
                        continue;
                    }
                    return (false, "", $"AI Error ({response.StatusCode}): {responseBody}");
                }

                using var doc = JsonDocument.Parse(responseBody);
                var reply = doc.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("message")
                    .GetProperty("content")
                    .GetString() ?? "";

                return (true, reply.Trim(), "");
            }
            catch (OperationCanceledException)
            {
                if (attempt == 1)
                {
                    await Task.Delay(1500, ct);
                    continue;
                }
                return (false, "", "The request took longer than 60 seconds. Please try asking a more specific question.");
            }
            catch (Exception ex)
            {
                if (attempt == 1)
                {
                    await Task.Delay(1500, ct);
                    continue;
                }
                return (false, "", $"Chat request failed: {ex.Message}");
            }
        }

        return (false, "", "Chat service temporarily unavailable.");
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
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var result = text.Trim();
        if (result.StartsWith("```json", StringComparison.OrdinalIgnoreCase)) result = result[7..];
        if (result.StartsWith("```", StringComparison.OrdinalIgnoreCase)) result = result[3..];
        if (result.EndsWith("```", StringComparison.OrdinalIgnoreCase)) result = result[..^3];
        return result.Trim();
    }
}

public interface IGradingService
{
    (byte Correct, decimal Percentage) Grade(ICollection<Question> questions, IDictionary<int, string> answers);
}

public class GradingService : IGradingService
{
    public (byte Correct, decimal Percentage) Grade(ICollection<Question> questions, IDictionary<int, string> answers)
    {
        byte correct = 0;
        foreach (var q in questions)
        {
            if (answers.TryGetValue(q.Id, out var ans) && ans.Trim().Equals(q.CorrectOption.Trim(), StringComparison.OrdinalIgnoreCase))
                correct++;
        }
        decimal pct = questions.Count > 0 ? Math.Round(((decimal)correct / questions.Count) * 100m, 2) : 0m;
        return (correct, pct);
    }
}