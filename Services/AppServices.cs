using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using UglyToad.PdfPig;
using Cerebro.Models;
using Cerebro.Models.Dtos;

namespace Cerebro.Services;

// 1. Multi-File & Multi-Format Document Parser
public interface IDocumentParserService
{
    Task<(bool IsValid, string ExtractedContent, string ContentType, string CombinedFileName, int TotalSizeKB, string ErrorMessage)>
        ParseFilesAsync(IList<IFormFile>? files);
    (bool IsValid, string ExtractedContent, string ErrorMessage) ParsePastedText(string? rawText);
}

public class DocumentParserService : IDocumentParserService
{
    private const long MaxTotalFileSize = 10 * 1024 * 1024; // 10 MB aggregate limit
    private const int MaxFileCount = 5;
    private static readonly string[] AllowedTextExts = { ".txt", ".pdf", ".docx" };
    private static readonly string[] AllowedImageExts = { ".png", ".jpg", ".jpeg", ".webp" };

    public async Task<(bool IsValid, string ExtractedContent, string ContentType, string CombinedFileName, int TotalSizeKB, string ErrorMessage)>
        ParseFilesAsync(IList<IFormFile>? files)
    {
        if (files == null || files.Count == 0)
            return (false, "", "", "", 0, "Please select at least one file to upload.");

        if (files.Count > MaxFileCount)
            return (false, "", "", "", 0, $"You can upload a maximum of {MaxFileCount} files per study session.");

        long totalBytes = files.Sum(f => f.Length);
        if (totalBytes > MaxTotalFileSize)
            return (false, "", "", "", 0, "Combined file size exceeds the 10 MB limit.");

        var combinedText = new StringBuilder();
        var fileNames = new List<string>();
        string detectedContentType = "text/plain";
        string lastImageUri = "";

        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();

            // Strict upfront security check for invalid file extensions
            if (!AllowedTextExts.Contains(ext) && !AllowedImageExts.Contains(ext))
            {
                return (false, "", "", "", 0, $"Unsupported file type for '{file.FileName}'. Allowed: .txt, .pdf, .docx, .png, .jpg, .jpeg, .webp");
            }

            fileNames.Add(file.FileName);

            try
            {
                if (ext == ".txt")
                {
                    using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
                    var text = await reader.ReadToEndAsync();
                    combinedText.AppendLine($"\n--- Source [{file.FileName}] ---\n{text}");
                }
                else if (ext == ".pdf")
                {
                    using var ms = new MemoryStream();
                    await file.CopyToAsync(ms);
                    using var pdf = PdfDocument.Open(ms.ToArray());
                    var sb = new StringBuilder();
                    foreach (var page in pdf.GetPages()) sb.AppendLine(page.Text);
                    combinedText.AppendLine($"\n--- Source [{file.FileName}] ---\n{sb}");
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
                        combinedText.AppendLine($"\n--- Source [{file.FileName}] ---\n{string.Join(" ", texts)}");
                    }
                }
                else if (AllowedImageExts.Contains(ext))
                {
                    using var ms = new MemoryStream();
                    await file.CopyToAsync(ms);
                    var base64 = Convert.ToBase64String(ms.ToArray());
                    var mime = ext == ".png" ? "image/png" : "image/jpeg";
                    lastImageUri = $"data:{mime};base64,{base64}";
                    detectedContentType = mime;
                }
            }
            catch (Exception ex)
            {
                return (false, "", "", "", 0, $"Error parsing '{file.FileName}': {ex.Message}");
            }
        }

        string finalContent = detectedContentType.StartsWith("image/") ? lastImageUri : combinedText.ToString().Trim();
        if (string.IsNullOrWhiteSpace(finalContent))
            return (false, "", "", "", 0, "No readable text or content found in uploaded files.");

        string combinedName = fileNames.Count == 1 ? fileNames[0] : $"{fileNames[0]} + {fileNames.Count - 1} other files";
        int sizeKb = (int)(totalBytes / 1024);

        return (true, finalContent, detectedContentType, combinedName, sizeKb, "");
    }

    public (bool IsValid, string ExtractedContent, string ErrorMessage) ParsePastedText(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText) || rawText.Trim().Length < 20)
            return (false, "", "Please paste at least 20 characters of study notes.");

        return (true, rawText.Trim(), "");
    }
}

// 2. Multimodal AI Quiz Service (OpenRouter Vision + Text)
public interface IAiQuizService
{
    Task<(bool Success, AiQuizDto? Quiz, int Tokens, string ErrorMessage)> GenerateQuizAsync(
        string content,
        string contentType,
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

    public async Task<(bool Success, AiQuizDto? Quiz, int Tokens, string ErrorMessage)> GenerateQuizAsync(
        string content,
        string contentType,
        int questionCount = 5,
        string difficulty = "Medium",
        CancellationToken ct = default)
    {
        var apiKey = _configuration["AiService:ApiKey"]?.Trim();
        var endpoint = _configuration["AiService:Endpoint"] ?? "https://openrouter.ai/api/v1/chat/completions";
        var modelId = _configuration["AiService:ModelId"] ?? "openrouter/free";

        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Contains("YOUR_OPENROUTER") || apiKey.Contains("PASTE_"))
        {
            return (false, null, 0, "OpenRouter API Key is missing. Please set it using: dotnet user-secrets set \"AiService:ApiKey\" \"your_key\"");
        }

        questionCount = Math.Clamp(questionCount, 5, 25);

        var systemPrompt = $@"
        You are an expert tutor. Analyze the provided study material and generate exactly {questionCount} multiple choice questions.
        Difficulty Level: {difficulty}.
        
        STRICT RULES:
        1. Return ONLY a valid JSON object matching the schema below.
        2. Do NOT output markdown wraps (no ```json or ```).
        3. Each question must have exactly 4 options: optionA, optionB, optionC, optionD.
        4. correctOption must be exactly one letter: 'A', 'B', 'C', or 'D'.
        5. explanation must be a clear pedagogical rationale for active recall.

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

        object userContent;
        if (contentType.StartsWith("image/"))
        {
            userContent = new object[]
            {
                new { type = "text", text = $"Generate {questionCount} questions at {difficulty} difficulty from this study image:" },
                new { type = "image_url", image_url = new { url = content } }
            };
        }
        else
        {
            var truncated = content.Length > 6500 ? content[..6500] : content;
            userContent = $"Study Material:\n{truncated}";
        }

        var payload = new
        {
            model = modelId,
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
                return (false, null, 0, $"AI Provider Error ({response.StatusCode}): {responseBody}");

            using var doc = JsonDocument.Parse(responseBody);
            var resultText = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString() ?? "";

            resultText = resultText.Trim();
            if (resultText.StartsWith("```json", StringComparison.OrdinalIgnoreCase)) resultText = resultText[7..];
            if (resultText.StartsWith("```", StringComparison.OrdinalIgnoreCase)) resultText = resultText[3..];
            if (resultText.EndsWith("```", StringComparison.OrdinalIgnoreCase)) resultText = resultText[..^3];
            resultText = resultText.Trim();

            var quiz = JsonSerializer.Deserialize<AiQuizDto>(resultText, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (quiz != null && quiz.Questions.Count >= 1)
                return (true, quiz, 1000, "");

            return (false, null, 0, "AI returned an incomplete question structure. Please retry.");
        }
        catch (OperationCanceledException)
        {
            return (false, null, 0, "Generation timed out. Please retry with a smaller question count or shorter notes.");
        }
        catch (Exception ex)
        {
            return (false, null, 0, $"Request failed: {ex.Message}");
        }
    }

    public async Task<(bool Success, string Reply, string ErrorMessage)> ChatWithNotesAsync(
        string notesContext,
        string userMessage,
        CancellationToken ct = default)
    {
        var apiKey = _configuration["AiService:ApiKey"]?.Trim();
        var endpoint = _configuration["AiService:Endpoint"] ?? "https://openrouter.ai/api/v1/chat/completions";
        var modelId = _configuration["AiService:ModelId"] ?? "openrouter/free";

        var truncatedContext = notesContext.Length > 5000 ? notesContext[..5000] : notesContext;

        var systemPrompt = @"
        You are Cerebro, an expert AI Study Companion. 
        Answer the student's questions concisely and clearly based strictly on their provided study material. 
        If asked for summaries, use bullet points and bold key concepts.
        If asked to explain a topic, use helpful analogies. Keep responses direct and low on conversational fluff.";

        var payload = new
        {
            model = modelId,
            messages = new[]
            {
                new { role = "system", content = $"{systemPrompt}\n\n=== Course Material Context ===\n{truncatedContext}" },
                new { role = "user", content = userMessage }
            },
            temperature = 0.4
        };

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {apiKey}");
            request.Headers.Add("HTTP-Referer", "http://localhost:5000");
            request.Headers.Add("X-Title", "Cerebro.NET");
            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

            var response = await _httpClient.SendAsync(request, linkedCts.Token);
            var responseBody = await response.Content.ReadAsStringAsync(linkedCts.Token);

            if (!response.IsSuccessStatusCode)
                return (false, "", $"AI Error ({response.StatusCode}): {responseBody}");

            using var doc = JsonDocument.Parse(responseBody);
            var reply = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString() ?? "";

            return (true, reply.Trim(), "");
        }
        catch (Exception ex)
        {
            return (false, "", $"Chat request failed: {ex.Message}");
        }
    }
}

// 3. Instant Domain Grading Service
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