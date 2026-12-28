using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cerebro.Data;
using Cerebro.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Cerebro.Tests;

public sealed record CapturedOpenRouterRequest(
    string Method,
    string Path,
    string? Authorization,
    string Body);

/// <summary>
/// Real loopback Kestrel HTTP server emulating OpenRouter's chat completions endpoint
/// so end-to-end tests exercise the full HttpClient -> JSON -> HTTP wire -> retry pipeline
/// with zero paid API calls.
/// </summary>
public sealed class MockOpenRouterServer : IAsyncDisposable
{
    private WebApplication? _app;
    private readonly ConcurrentQueue<CapturedOpenRouterRequest> _requests = new();
    private readonly ConcurrentQueue<Func<CapturedOpenRouterRequest, (int StatusCode, string Body)>> _queue = new();

    public string EndpointUrl { get; private set; } = string.Empty;

    public IReadOnlyList<CapturedOpenRouterRequest> Requests => _requests.ToArray();

    public void Clear()
    {
        while (_requests.TryDequeue(out _)) { }
        while (_queue.TryDequeue(out _)) { }
    }

    public void EnqueueResponse(int statusCode, string jsonBody) =>
        _queue.Enqueue(_ => (statusCode, jsonBody));

    public void EnqueueHandler(Func<CapturedOpenRouterRequest, (int StatusCode, string Body)> handler) =>
        _queue.Enqueue(handler);

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        app.MapPost("/api/v1/chat/completions", async (HttpContext ctx) =>
        {
            using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
            var body = await reader.ReadToEndAsync();
            var captured = new CapturedOpenRouterRequest(
                ctx.Request.Method,
                ctx.Request.Path.Value ?? string.Empty,
                ctx.Request.Headers.Authorization.FirstOrDefault(),
                body);

            _requests.Enqueue(captured);

            var (status, responseBody) = _queue.TryDequeue(out var handler)
                ? handler(captured)
                : (500, "{\"error\":\"UNEXPECTED_MOCK_EMPTY_QUEUE\"}");

            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(responseBody);
        });

        await app.StartAsync();
        _app = app;

        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        var baseUrl = addresses?.Addresses.FirstOrDefault()
            ?? throw new InvalidOperationException("MockOpenRouterServer failed to bind a loopback address.");
        EndpointUrl = $"{baseUrl.TrimEnd('/')}/api/v1/chat/completions";
    }

    public async ValueTask DisposeAsync()
    {
        if (_app != null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            _app = null;
        }
    }
}

public sealed class EndToEndWebFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"cerebro_e2e_{Guid.NewGuid():N}.db");

    public MockOpenRouterServer MockOpenRouter { get; } = new();
    public SqlCaptureInterceptor SqlCapture { get; } = new();

    public async Task InitializeAsync()
    {
        await MockOpenRouter.StartAsync();
    }

    public new async Task DisposeAsync()
    {
        Dispose();
        await MockOpenRouter.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:SqliteConnection", $"Data Source={_dbPath};Pooling=False");
        builder.UseSetting("AdminSeed:Email", "admin@cerebro.local");
        builder.UseSetting("AdminSeed:Password", "Admin@1234");
        builder.UseSetting("AiService:Endpoint", MockOpenRouter.EndpointUrl);
        builder.UseSetting("AiService:ApiKey", "test-local-mock-key");
        builder.UseSetting("AiService:ModelId", "mock/text-model");
        builder.UseSetting("AiService:VisionModelId", "mock/vision-model");
        builder.UseSetting("AiService:TimeoutSeconds", "15");
        builder.UseSetting("AiService:MaxRetries", "1");
        builder.UseSetting("AiService:QuizCooldownSeconds", "30");
        builder.UseSetting("AiService:ChatCooldownSeconds", "10");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlite($"Data Source={_dbPath};Pooling=False").AddInterceptors(SqlCapture));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
        {
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { /* ignore locked temp file cleanup */ }
            }
        }
    }
}

public sealed class EndToEndFlowTests : IClassFixture<EndToEndWebFactory>
{
    private const string DefaultQuizTitle = "E2E Operating Systems Quiz";
    private const string ExplanationSentinel = "UNIQUE_EXPLANATION_SENTINEL_12345";
    private static readonly byte[] ValidPngBytes = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };

    private readonly EndToEndWebFactory _factory;

    public EndToEndFlowTests(EndToEndWebFactory factory)
    {
        _factory = factory;
        _factory.MockOpenRouter.Clear();
    }

    private HttpClient CreateClient(bool allowAutoRedirect = false) =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = allowAutoRedirect,
            HandleCookies = true,
            BaseAddress = new Uri("https://localhost")
        });

    private static string ExtractAntiForgeryToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "Could not find __RequestVerificationToken in HTML response.");
        return match.Groups[1].Value;
    }

    private static string UniqueEmail(string prefix) => $"{prefix}_{Guid.NewGuid():N}@cerebro.local";

    private async Task<HttpClient> RegisterAndLoginNewStudentAsync(string email, string password = "Password123")
    {
        var client = CreateClient(allowAutoRedirect: false);
        var registerPage = await client.GetStringAsync("/Account/Register");
        var token = ExtractAntiForgeryToken(registerPage);

        var resp = await client.PostAsync("/Account/Register", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = password,
            ["Input.ConfirmPassword"] = password,
            ["__RequestVerificationToken"] = token
        }));

        Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        Assert.Equal("/", resp.Headers.Location?.ToString());
        return client;
    }

    private async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password)
    {
        var loginPage = await client.GetStringAsync("/Account/Login");
        var token = ExtractAntiForgeryToken(loginPage);
        return await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = password,
            ["__RequestVerificationToken"] = token
        }));
    }

    private async Task<HttpResponseMessage> LogoutAsync(HttpClient client)
    {
        var home = await client.GetStringAsync("/");
        var token = ExtractAntiForgeryToken(home);
        return await client.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        }));
    }

    private static string BuildOpenRouterJsonResponse(string content, int promptTokens = 120, int completionTokens = 240)
    {
        var payload = new
        {
            choices = new[]
            {
                new { message = new { role = "assistant", content } }
            },
            usage = new
            {
                prompt_tokens = promptTokens,
                completion_tokens = completionTokens
            }
        };
        return JsonSerializer.Serialize(payload);
    }

    private static string BuildValidQuizContentJson(string title = DefaultQuizTitle)
    {
        var quiz = new
        {
            title,
            questions = new[]
            {
                new { questionText = "Q1 text?", optionA = "Alpha", optionB = "Beta", optionC = "Gamma", optionD = "Delta", correctOption = "A", explanation = ExplanationSentinel },
                new { questionText = "Q2 text?", optionA = "One", optionB = "Two", optionC = "Three", optionD = "Four", correctOption = "B", explanation = ExplanationSentinel },
                new { questionText = "Q3 text?", optionA = "Red", optionB = "Green", optionC = "Blue", optionD = "Yellow", correctOption = "C", explanation = ExplanationSentinel },
                new { questionText = "Q4 text?", optionA = "Cat", optionB = "Dog", optionC = "Bird", optionD = "Fish", correctOption = "D", explanation = ExplanationSentinel },
                new { questionText = "Q5 text?", optionA = "Sun", optionB = "Moon", optionC = "Star", optionD = "Planet", correctOption = "A", explanation = ExplanationSentinel }
            }
        };
        return JsonSerializer.Serialize(quiz);
    }

    private static MultipartFormDataContent BuildUploadForm(
        string token,
        params (string FileName, string ContentType, byte[] Bytes)[] files)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(token), "__RequestVerificationToken");
        form.Add(new StringContent("5"), "QuestionCount");
        form.Add(new StringContent("Medium"), "Difficulty");

        foreach (var (fileName, contentType, bytes) in files)
        {
            var fileContent = new ByteArrayContent(bytes);
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            form.Add(fileContent, "DocumentFiles", fileName);
        }
        return form;
    }

    private static byte[] BuildMinimalValidPdfBytes(string text)
    {
        // Minimal valid PDF 1.4 document parseable by PdfPig.
        var streamData = $"BT /F1 12 Tf 72 720 Td ({text}) Tj ET";
        var objects = new List<string>
        {
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n",
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /Resources << /Font << /F1 4 0 R >> >> /MediaBox [0 0 612 792] /Contents 5 0 R >>\nendobj\n",
            "4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n",
            $"5 0 obj\n<< /Length {Encoding.ASCII.GetByteCount(streamData)} >>\nstream\n{streamData}\nendstream\nendobj\n"
        };

        var sb = new StringBuilder();
        sb.Append("%PDF-1.4\n");
        var offsets = new List<int> { 0 };
        foreach (var obj in objects)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(obj);
        }

        var xrefPos = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objects.Count + 1}\n");
        sb.Append("0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1))
            sb.Append($"{offset:D10} 00000 n \n");

        sb.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static byte[] BuildValidDocxBytes(string text)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var ct = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
                ct.Write("<Types/>");

            using (var doc = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
                doc.Write($"<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>{text}</w:t></w:r></w:p></w:body></w:document>");
        }
        return ms.ToArray();
    }

    private static byte[] BuildDocxZipBombBytes()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var ct = zip.CreateEntry("[Content_Types].xml").Open())
                ct.Write(Encoding.UTF8.GetBytes("<Types/>"));

            using var doc = zip.CreateEntry("word/document.xml", CompressionLevel.SmallestSize).Open();
            var zeros = new byte[1024 * 1024];
            for (int i = 0; i < 26; i++)
                doc.Write(zeros, 0, zeros.Length);
        }
        return ms.ToArray();
    }

    private static int ParseTrailingId(string? location, string prefix)
    {
        Assert.NotNull(location);
        Assert.StartsWith(prefix, location, StringComparison.OrdinalIgnoreCase);
        var idStr = location[prefix.Length..].Split('?')[0].Trim('/');
        Assert.True(int.TryParse(idStr, out var id), $"Could not parse integer ID from '{location}'.");
        return id;
    }

    [Fact]
    public async Task AuthAndRbac_RegisterLoginLogoutLockoutAndAdminAccess()
    {
        var studentEmail = UniqueEmail("auth_student");
        const string password = "Password123";

        // Register -> auto-signed-in
        var client = await RegisterAndLoginNewStudentAsync(studentEmail, password);
        var homeAfterReg = await client.GetStringAsync("/");
        Assert.Contains(studentEmail, homeAfterReg);

        // Logout
        var logoutResp = await LogoutAsync(client);
        Assert.Equal(HttpStatusCode.Redirect, logoutResp.StatusCode);

        // Login with correct password succeeds
        var loginResp = await LoginAsync(client, studentEmail, password);
        Assert.Equal(HttpStatusCode.Redirect, loginResp.StatusCode);

        // Logout then trigger 5-attempt lockout
        await LogoutAsync(client);
        string lastLoginHtml = string.Empty;
        for (int i = 0; i < 5; i++)
        {
            var badResp = await LoginAsync(client, studentEmail, "WrongPass999");
            Assert.Equal(HttpStatusCode.OK, badResp.StatusCode);
            lastLoginHtml = await badResp.Content.ReadAsStringAsync();
        }
        Assert.Contains("locked", lastLoginHtml, StringComparison.OrdinalIgnoreCase);

        // Even correct password is rejected while locked out
        var lockedResp = await LoginAsync(client, studentEmail, password);
        Assert.Equal(HttpStatusCode.OK, lockedResp.StatusCode);
        Assert.Contains("locked", await lockedResp.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Admin route: anon -> 302 login
        var anonClient = CreateClient(allowAutoRedirect: false);
        var anonAdmin = await anonClient.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Redirect, anonAdmin.StatusCode);
        Assert.Contains("/Account/Login", anonAdmin.Headers.Location?.ToString());

        // Admin route: regular student -> 302 AccessDenied -> 403
        var rbacStudentEmail = UniqueEmail("rbac_student");
        var studentClient = await RegisterAndLoginNewStudentAsync(rbacStudentEmail);
        var studentAdminRedirect = await studentClient.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Redirect, studentAdminRedirect.StatusCode);
        Assert.Contains("/Account/AccessDenied", studentAdminRedirect.Headers.Location?.ToString());
        var accessDeniedResp = await studentClient.GetAsync(studentAdminRedirect.Headers.Location);
        Assert.Equal(HttpStatusCode.Forbidden, accessDeniedResp.StatusCode);

        // Admin route: seeded Admin -> 200
        var adminClient = CreateClient(allowAutoRedirect: false);
        var adminLogin = await LoginAsync(adminClient, "admin@cerebro.local", "Admin@1234");
        Assert.Equal(HttpStatusCode.Redirect, adminLogin.StatusCode);
        var adminResp = await adminClient.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.OK, adminResp.StatusCode);
        Assert.Contains("Administrator Dashboard", await adminResp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task DocumentUploads_ValidFormatsPersistAndInvalidOrOversizedRejected()
    {
        var email = UniqueEmail("uploads");
        var client = await RegisterAndLoginNewStudentAsync(email);
        string userId;
        using (var scope = _factory.Services.CreateScope())
            userId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email))!.Id;

        var validUploads = new[]
        {
            ("notes.txt", "text/plain", Encoding.UTF8.GetBytes("Virtual memory paging and TLB lookups.")),
            ("slides.pdf", "application/pdf", BuildMinimalValidPdfBytes("PDF study notes content")),
            ("chapter.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", BuildValidDocxBytes("DOCX chapter study notes")),
            ("diagram.png", "image/png", ValidPngBytes)
        };

        foreach (var upload in validUploads)
        {
            var token = ExtractAntiForgeryToken(await client.GetStringAsync("/"));
            using var form = BuildUploadForm(token, upload);
            var resp = await client.PostAsync("/?handler=UploadAndChat", form);
            Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
            var docId = ParseTrailingId(resp.Headers.Location?.ToString(), "/Chat/");
            Assert.True(docId > 0);
        }

        // Valid pasted notes
        var pasteToken = ExtractAntiForgeryToken(await client.GetStringAsync("/"));
        var pasteResp = await client.PostAsync("/?handler=PasteAndChat", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["PastedTitle"] = "Deadlocks Summary",
            ["PastedContent"] = "Mutual exclusion, hold and wait, no preemption, and circular wait conditions.",
            ["__RequestVerificationToken"] = pasteToken
        }));
        Assert.Equal(HttpStatusCode.Redirect, pasteResp.StatusCode);
        Assert.True(ParseTrailingId(pasteResp.Headers.Location?.ToString(), "/Chat/") > 0);

        int countAfterValid;
        using (var scope = _factory.Services.CreateScope())
            countAfterValid = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .StudyDocuments.CountAsync(d => d.UserId == userId);
        Assert.Equal(5, countAfterValid);

        // Spoofed PDF rejected
        var spoofToken = ExtractAntiForgeryToken(await client.GetStringAsync("/"));
        using (var spoofForm = BuildUploadForm(spoofToken, ("spoof.pdf", "application/pdf", Encoding.UTF8.GetBytes("NOT A PDF HEADER"))))
        {
            var resp = await client.PostAsync("/?handler=UploadAndChat", spoofForm);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Contains("valid PDF", await resp.Content.ReadAsStringAsync());
        }

        // DOCX zip-bomb rejected
        var bombToken = ExtractAntiForgeryToken(await client.GetStringAsync("/"));
        using (var bombForm = BuildUploadForm(bombToken, ("bomb.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", BuildDocxZipBombBytes())))
        {
            var resp = await client.PostAsync("/?handler=UploadAndChat", bombForm);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Contains("uncompressed size limit", await resp.Content.ReadAsStringAsync());
        }

        // Oversized upload (>10 MB aggregate, <= 12 MB multipart limit) rejected
        var bigToken = ExtractAntiForgeryToken(await client.GetStringAsync("/"));
        using (var bigForm = BuildUploadForm(bigToken, ("huge.txt", "text/plain", new byte[10 * 1024 * 1024 + 1024])))
        {
            var resp = await client.PostAsync("/?handler=UploadAndChat", bigForm);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Contains("10 MB", await resp.Content.ReadAsStringAsync());
        }

        int countAfterInvalid;
        using (var scope = _factory.Services.CreateScope())
            countAfterInvalid = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .StudyDocuments.CountAsync(d => d.UserId == userId);
        Assert.Equal(countAfterValid, countAfterInvalid);
    }

    [Fact]
    public async Task QuizGeneration_SuccessRetryRecoveryFailureAtomicityAndVisionFallback()
    {
        // 1. Atomic success: Doc + Quiz + TokenLog saved together
        var email1 = UniqueEmail("quiz_ok");
        var client1 = await RegisterAndLoginNewStudentAsync(email1);
        _factory.MockOpenRouter.Clear();
        _factory.MockOpenRouter.EnqueueResponse(200, BuildOpenRouterJsonResponse(BuildValidQuizContentJson("Atomic Quiz"), 120, 240));

        var tok1 = ExtractAntiForgeryToken(await client1.GetStringAsync("/"));
        using (var form = BuildUploadForm(tok1, ("os.txt", "text/plain", Encoding.UTF8.GetBytes("Kernel scheduling and context switching notes."))))
        {
            var resp = await client1.PostAsync("/?handler=UploadAndGenerateQuiz", form);
            Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
            var quizId = ParseTrailingId(resp.Headers.Location?.ToString(), "/TakeQuiz/");

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var userId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email1))!.Id;
            Assert.Equal(1, await db.StudyDocuments.CountAsync(d => d.UserId == userId));
            Assert.Equal(1, await db.Quizzes.CountAsync(q => q.Id == quizId && q.CreatedByUserId == userId));
            Assert.Equal(5, await db.Questions.CountAsync(q => q.QuizId == quizId));
            var log = await db.TokenLogs.SingleAsync(t => t.UserId == userId);
            Assert.Equal(120, log.PromptTokens);
            Assert.Equal(240, log.CompletionTokens);
            Assert.Equal("mock/text-model", log.ModelName);
        }

        Assert.Single(_factory.MockOpenRouter.Requests);
        Assert.Equal("Bearer test-local-mock-key", _factory.MockOpenRouter.Requests[0].Authorization);

        // 2. HTTP 429 once -> retries and succeeds on 2nd attempt
        var email2 = UniqueEmail("quiz_retry");
        var client2 = await RegisterAndLoginNewStudentAsync(email2);
        _factory.MockOpenRouter.Clear();
        _factory.MockOpenRouter.EnqueueResponse(429, "{\"error\":\"rate limited\"}");
        _factory.MockOpenRouter.EnqueueResponse(200, BuildOpenRouterJsonResponse(BuildValidQuizContentJson("Retry Quiz"), 80, 160));

        var tok2 = ExtractAntiForgeryToken(await client2.GetStringAsync("/"));
        using (var form = BuildUploadForm(tok2, ("retry.txt", "text/plain", Encoding.UTF8.GetBytes("Distributed consensus Raft leader election notes."))))
        {
            var resp = await client2.PostAsync("/?handler=UploadAndGenerateQuiz", form);
            Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
            Assert.True(ParseTrailingId(resp.Headers.Location?.ToString(), "/TakeQuiz/") > 0);
        }
        Assert.Equal(2, _factory.MockOpenRouter.Requests.Count);

        // 3. Repeated HTTP 500 -> graceful error, zero orphan rows, no upstream leak
        var email3 = UniqueEmail("quiz_500");
        var client3 = await RegisterAndLoginNewStudentAsync(email3);
        _factory.MockOpenRouter.Clear();
        _factory.MockOpenRouter.EnqueueResponse(500, "{\"error\":\"INTERNAL_SECRET_TRACE_999\"}");
        _factory.MockOpenRouter.EnqueueResponse(500, "{\"error\":\"INTERNAL_SECRET_TRACE_999\"}");

        var tok3 = ExtractAntiForgeryToken(await client3.GetStringAsync("/"));
        using (var form = BuildUploadForm(tok3, ("fail.txt", "text/plain", Encoding.UTF8.GetBytes("Database isolation levels and MVCC notes."))))
        {
            var resp = await client3.PostAsync("/?handler=UploadAndGenerateQuiz", form);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var html = await resp.Content.ReadAsStringAsync();
            Assert.Contains("temporarily unavailable", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("INTERNAL_SECRET_TRACE_999", html);
        }

        Assert.Equal(2, _factory.MockOpenRouter.Requests.Count);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var userId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email3))!.Id;
            Assert.Equal(0, await db.StudyDocuments.CountAsync(d => d.UserId == userId));
            Assert.Equal(0, await db.Quizzes.CountAsync(q => q.CreatedByUserId == userId));
            Assert.Equal(0, await db.TokenLogs.CountAsync(t => t.UserId == userId));
        }

        // 4. Vision fallback (text + image): 400 on vision model -> falls back to text-only with omission note
        var email4 = UniqueEmail("quiz_vision_fb");
        var client4 = await RegisterAndLoginNewStudentAsync(email4);
        _factory.MockOpenRouter.Clear();
        _factory.MockOpenRouter.EnqueueResponse(400, "{\"error\":\"vision rejected\"}");
        _factory.MockOpenRouter.EnqueueResponse(200, BuildOpenRouterJsonResponse(BuildValidQuizContentJson("Fallback Quiz"), 90, 180));

        var tok4 = ExtractAntiForgeryToken(await client4.GetStringAsync("/"));
        using (var form = BuildUploadForm(
            tok4,
            ("notes.txt", "text/plain", Encoding.UTF8.GetBytes("TCP three-way handshake and congestion control.")),
            ("diagram.png", "image/png", ValidPngBytes)))
        {
            var resp = await client4.PostAsync("/?handler=UploadAndGenerateQuiz", form);
            Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
            Assert.True(ParseTrailingId(resp.Headers.Location?.ToString(), "/TakeQuiz/") > 0);
        }

        Assert.Equal(2, _factory.MockOpenRouter.Requests.Count);
        using (var firstJson = JsonDocument.Parse(_factory.MockOpenRouter.Requests[0].Body))
        {
            Assert.Equal("mock/vision-model", firstJson.RootElement.GetProperty("model").GetString());
            Assert.Contains("image_url", _factory.MockOpenRouter.Requests[0].Body);
        }
        using (var secondJson = JsonDocument.Parse(_factory.MockOpenRouter.Requests[1].Body))
        {
            Assert.Equal("mock/text-model", secondJson.RootElement.GetProperty("model").GetString());
            Assert.DoesNotContain("image_url", _factory.MockOpenRouter.Requests[1].Body);
            Assert.Contains("[Note: Slide images omitted during fallback.", _factory.MockOpenRouter.Requests[1].Body);
        }

        // 5. Image-only HTTP 400 -> fails cleanly with ZERO retry and zero DB rows
        var email5 = UniqueEmail("quiz_img_only");
        var client5 = await RegisterAndLoginNewStudentAsync(email5);
        _factory.MockOpenRouter.Clear();
        _factory.MockOpenRouter.EnqueueResponse(400, "{\"error\":\"image unsupported\"}");

        var tok5 = ExtractAntiForgeryToken(await client5.GetStringAsync("/"));
        using (var form = BuildUploadForm(tok5, ("only.png", "image/png", ValidPngBytes)))
        {
            var resp = await client5.PostAsync("/?handler=UploadAndGenerateQuiz", form);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Contains("400", await resp.Content.ReadAsStringAsync());
        }

        Assert.Single(_factory.MockOpenRouter.Requests);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var userId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email5))!.Id;
            Assert.Equal(0, await db.StudyDocuments.CountAsync(d => d.UserId == userId));
        }
    }

    [Fact]
    public async Task TakeQuiz_Grade_ReviewQuizMasksAnswers_AndHistorySkipsExtractedText()
    {
        var email = UniqueEmail("quiz_flow");
        var client = await RegisterAndLoginNewStudentAsync(email);
        _factory.MockOpenRouter.Clear();
        _factory.MockOpenRouter.EnqueueResponse(200, BuildOpenRouterJsonResponse(BuildValidQuizContentJson("Graded E2E Quiz")));

        var homeToken = ExtractAntiForgeryToken(await client.GetStringAsync("/"));
        using var form = BuildUploadForm(homeToken, ("graded-notes.txt", "text/plain", Encoding.UTF8.GetBytes("Memory hierarchy, caching, and CPU pipelines.")));
        var genResp = await client.PostAsync("/?handler=UploadAndGenerateQuiz", form);
        Assert.Equal(HttpStatusCode.Redirect, genResp.StatusCode);
        var quizId = ParseTrailingId(genResp.Headers.Location?.ToString(), "/TakeQuiz/");

        // Fetch TakeQuiz page to parse real anti-forgery token
        var takeQuizHtml = await client.GetStringAsync($"/TakeQuiz/{quizId}");
        var submitToken = ExtractAntiForgeryToken(takeQuizHtml);

        List<Question> questions;
        string userId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            userId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email))!.Id;
            questions = await db.Questions.Where(q => q.QuizId == quizId).OrderBy(q => q.OrderIndex).ToListAsync();
        }
        Assert.Equal(5, questions.Count);

        // Submit 4 right (Q1=A, Q2=B, Q4=D, Q5=A) and 1 wrong (Q3=D instead of C)
        var submission = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = submitToken,
            [$"Answers[{questions[0].Id}]"] = "A",
            [$"Answers[{questions[1].Id}]"] = "B",
            [$"Answers[{questions[2].Id}]"] = "D",
            [$"Answers[{questions[3].Id}]"] = "D",
            [$"Answers[{questions[4].Id}]"] = "A"
        };

        var gradeResp = await client.PostAsync($"/TakeQuiz/{quizId}", new FormUrlEncodedContent(submission));
        Assert.Equal(HttpStatusCode.OK, gradeResp.StatusCode);
        var gradedHtml = await gradeResp.Content.ReadAsStringAsync();
        Assert.Contains("80.0%", gradedHtml);

        QuizAttempt attempt;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            attempt = await db.QuizAttempts.SingleAsync(a => a.QuizId == quizId && a.StudentId == userId);
        }
        Assert.Equal(4, attempt.CorrectAnswers);
        Assert.Equal(5, attempt.TotalQuestions);
        Assert.Equal(80m, attempt.ScorePercentage);

        // Anti-cheat ReviewQuiz must NOT reveal explanations or correct option on missed question
        var reviewResp = await client.GetAsync($"/ReviewQuiz/{attempt.Id}");
        Assert.Equal(HttpStatusCode.OK, reviewResp.StatusCode);
        var reviewHtml = await reviewResp.Content.ReadAsStringAsync();
        Assert.Contains("Mistake Made", reviewHtml);
        Assert.Contains("Your Submission: D", reviewHtml);
        Assert.DoesNotContain(ExplanationSentinel, reviewHtml);
        var q3Start = reviewHtml.IndexOf("Q3 text?", StringComparison.Ordinal);
        var q4Start = reviewHtml.IndexOf("Q4 text?", StringComparison.Ordinal);
        Assert.True(q3Start > 0 && q4Start > q3Start);
        var q3Block = reviewHtml[q3Start..q4Start];
        Assert.DoesNotContain("list-group-item-success", q3Block);
        Assert.DoesNotContain("Correct Answer", q3Block, StringComparison.OrdinalIgnoreCase);

        // History renders title + filename without querying ExtractedText
        _factory.SqlCapture.Clear();
        var historyResp = await client.GetAsync("/History");
        Assert.Equal(HttpStatusCode.OK, historyResp.StatusCode);
        var historyHtml = await historyResp.Content.ReadAsStringAsync();
        Assert.Contains("Graded E2E Quiz", historyHtml);
        Assert.Contains("graded-notes.txt", historyHtml);

        var sqlCommands = _factory.SqlCapture.Commands.ToArray();
        Assert.NotEmpty(sqlCommands);
        Assert.DoesNotContain(sqlCommands, sql => sql.Contains("ExtractedText", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ChatQa_PromptBoundaryRateLimitValidationAndErrorSanitization()
    {
        var email = UniqueEmail("chat_e2e");
        var client = await RegisterAndLoginNewStudentAsync(email);

        var homeToken = ExtractAntiForgeryToken(await client.GetStringAsync("/"));
        using var uploadForm = BuildUploadForm(homeToken, ("chat-notes.txt", "text/plain", Encoding.UTF8.GetBytes("UNIQUE_NOTES_PAYLOAD_ABC binary search trees.")));
        var uploadResp = await client.PostAsync("/?handler=UploadAndChat", uploadForm);
        Assert.Equal(HttpStatusCode.Redirect, uploadResp.StatusCode);
        var docId = ParseTrailingId(uploadResp.Headers.Location?.ToString(), "/Chat/");

        var chatHtml = await client.GetStringAsync($"/Chat/{docId}");
        var csrfToken = ExtractAntiForgeryToken(chatHtml);

        // 1. Valid chat message -> <study_material> inside user role, NOT system role; TokenLog recorded
        _factory.MockOpenRouter.Clear();
        _factory.MockOpenRouter.EnqueueResponse(200, BuildOpenRouterJsonResponse("BST lookup is O(log n) average.", 45, 30));

        var req1 = new HttpRequestMessage(HttpMethod.Post, $"/Chat/{docId}?handler=SendMessage")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { message = "What is BST lookup time?" }), Encoding.UTF8, "application/json")
        };
        req1.Headers.Add("RequestVerificationToken", csrfToken);

        var resp1 = await client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
        var json1 = await resp1.Content.ReadAsStringAsync();
        Assert.Contains("O(log n)", json1);

        Assert.Single(_factory.MockOpenRouter.Requests);
        using (var wireDoc = JsonDocument.Parse(_factory.MockOpenRouter.Requests[0].Body))
        {
            var messages = wireDoc.RootElement.GetProperty("messages");
            var systemMsg = messages[0];
            var userMsg = messages[1];
            Assert.Equal("system", systemMsg.GetProperty("role").GetString());
            Assert.Equal("user", userMsg.GetProperty("role").GetString());
            Assert.DoesNotContain("UNIQUE_NOTES_PAYLOAD_ABC", systemMsg.GetProperty("content").GetString() ?? string.Empty);
            Assert.DoesNotContain("What is BST lookup time?", systemMsg.GetProperty("content").GetString() ?? string.Empty);
            var userContent = userMsg.GetProperty("content").GetString() ?? string.Empty;
            Assert.Contains("<study_material>", userContent);
            Assert.Contains("UNIQUE_NOTES_PAYLOAD_ABC", userContent);
            Assert.Contains("</study_material>", userContent);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var userId = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email))!.Id;
            var log = await db.TokenLogs.SingleAsync(t => t.UserId == userId);
            Assert.Equal(45, log.PromptTokens);
            Assert.Equal(30, log.CompletionTokens);
        }

        // 2. Immediate second chat POST inside cooldown -> 429 + Retry-After
        var req2 = new HttpRequestMessage(HttpMethod.Post, $"/Chat/{docId}?handler=SendMessage")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { message = "Too fast!" }), Encoding.UTF8, "application/json")
        };
        req2.Headers.Add("RequestVerificationToken", csrfToken);

        var resp2 = await client.SendAsync(req2);
        Assert.Equal(HttpStatusCode.TooManyRequests, resp2.StatusCode);
        Assert.True(resp2.Headers.TryGetValues("Retry-After", out var retryValues));
        Assert.True(int.TryParse(retryValues.Single(), out var retrySeconds) && retrySeconds > 0);

        // 3. Oversized chat message (>4000 chars) -> 400
        var req3 = new HttpRequestMessage(HttpMethod.Post, $"/Chat/{docId}?handler=SendMessage")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { message = new string('x', 4001) }), Encoding.UTF8, "application/json")
        };
        req3.Headers.Add("RequestVerificationToken", csrfToken);

        var resp3 = await client.SendAsync(req3);
        Assert.Equal(HttpStatusCode.BadRequest, resp3.StatusCode);

        // 4. Upstream 500 on fresh user -> 502 with sanitized error (no raw body leaked)
        var email2 = UniqueEmail("chat_500");
        var client2 = await RegisterAndLoginNewStudentAsync(email2);
        var tok2 = ExtractAntiForgeryToken(await client2.GetStringAsync("/"));
        using var upload2 = BuildUploadForm(tok2, ("err.txt", "text/plain", Encoding.UTF8.GetBytes("Some notes for chat error sanitization test.")));
        var upResp2 = await client2.PostAsync("/?handler=UploadAndChat", upload2);
        var docId2 = ParseTrailingId(upResp2.Headers.Location?.ToString(), "/Chat/");
        var chatToken2 = ExtractAntiForgeryToken(await client2.GetStringAsync($"/Chat/{docId2}"));

        _factory.MockOpenRouter.Clear();
        _factory.MockOpenRouter.EnqueueResponse(500, "{\"error\":\"RAW_UPSTREAM_BODY_SECRET_42\"}");
        _factory.MockOpenRouter.EnqueueResponse(500, "{\"error\":\"RAW_UPSTREAM_BODY_SECRET_42\"}");

        var req4 = new HttpRequestMessage(HttpMethod.Post, $"/Chat/{docId2}?handler=SendMessage")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { message = "Hello?" }), Encoding.UTF8, "application/json")
        };
        req4.Headers.Add("RequestVerificationToken", chatToken2);

        var resp4 = await client2.SendAsync(req4);
        Assert.Equal(HttpStatusCode.BadGateway, resp4.StatusCode);
        var body4 = await resp4.Content.ReadAsStringAsync();
        Assert.Contains("temporarily unavailable", body4, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("RAW_UPSTREAM_BODY_SECRET_42", body4);
    }

    [Fact]
    public async Task CrossUserIdor_UserBCannotAccessOrDeleteUserAResources()
    {
        var emailA = UniqueEmail("idor_a");
        var emailB = UniqueEmail("idor_b");
        var clientA = await RegisterAndLoginNewStudentAsync(emailA);
        var clientB = await RegisterAndLoginNewStudentAsync(emailB);

        int docAId;
        int quizAId;
        int attemptAId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var userA = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(emailA);
            Assert.NotNull(userA);

            var doc = new StudyDocument
            {
                UserId = userA.Id,
                FileName = "user-a-private.txt",
                ContentType = "text/plain",
                FileSizeKB = 1,
                ExtractedText = "Private study notes belonging to User A."
            };
            var quiz = new Quiz
            {
                Document = doc,
                CreatedByUserId = userA.Id,
                Title = "User A Private Quiz",
                ModelUsed = "mock/text-model",
                Questions =
                {
                    new Question
                    {
                        OrderIndex = 1,
                        QuestionText = "Private question?",
                        OptionA = "A1",
                        OptionB = "B1",
                        OptionC = "C1",
                        OptionD = "D1",
                        CorrectOption = "A",
                        Explanation = "Private explanation."
                    }
                }
            };
            var attempt = new QuizAttempt
            {
                Quiz = quiz,
                StudentId = userA.Id,
                TotalQuestions = 1,
                CorrectAnswers = 1,
                ScorePercentage = 100m,
                SubmittedAnswersJson = "{}"
            };
            db.QuizAttempts.Add(attempt);
            await db.SaveChangesAsync();

            docAId = doc.Id;
            quizAId = quiz.Id;
            attemptAId = attempt.Id;
        }

        var tokenB = ExtractAntiForgeryToken(await clientB.GetStringAsync("/"));

        // Chat GET & POST denied
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/Chat/{docAId}")).StatusCode);
        var chatPost = new HttpRequestMessage(HttpMethod.Post, $"/Chat/{docAId}?handler=SendMessage")
        {
            Content = new StringContent("{\"message\":\"steal\"}", Encoding.UTF8, "application/json")
        };
        chatPost.Headers.Add("RequestVerificationToken", tokenB);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.SendAsync(chatPost)).StatusCode);

        // TakeQuiz GET & POST denied
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/TakeQuiz/{quizAId}")).StatusCode);
        var takePost = await clientB.PostAsync($"/TakeQuiz/{quizAId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = tokenB
        }));
        Assert.Equal(HttpStatusCode.NotFound, takePost.StatusCode);

        // ReviewQuiz GET denied
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/ReviewQuiz/{attemptAId}")).StatusCode);

        // History delete POST denied
        var deletePost = await clientB.PostAsync($"/History?handler=DeleteAttempt&id={attemptAId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = tokenB
        }));
        Assert.Equal(HttpStatusCode.NotFound, deletePost.StatusCode);

        // User A's records remain completely untouched
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.True(await db.StudyDocuments.AnyAsync(d => d.Id == docAId));
            Assert.True(await db.Quizzes.AnyAsync(q => q.Id == quizAId));
            Assert.True(await db.QuizAttempts.AnyAsync(a => a.Id == attemptAId));
        }

        // Sanity check: User A can still load own resources
        Assert.Equal(HttpStatusCode.OK, (await clientA.GetAsync($"/Chat/{docAId}")).StatusCode);
    }

    [Fact]
    public async Task StaticAssets_JsAndCssReturn200WithExpectedContentTypes()
    {
        var client = CreateClient(allowAutoRedirect: true);

        foreach (var jsPath in new[] { "/js/layout.js", "/js/studio.js", "/js/chat.js", "/js/site.js" })
        {
            var resp = await client.GetAsync(jsPath);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
            Assert.True(
                mediaType.Contains("javascript", StringComparison.OrdinalIgnoreCase),
                $"Expected JavaScript Content-Type for {jsPath}, got '{mediaType}'.");
        }

        var cssResp = await client.GetAsync("/css/site.css");
        Assert.Equal(HttpStatusCode.OK, cssResp.StatusCode);
        Assert.Equal("text/css", cssResp.Content.Headers.ContentType?.MediaType);
    }
}
