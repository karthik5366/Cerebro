using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Cerebro.Data;
using Cerebro.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Cerebro.Tests;

public sealed class SqlCaptureInterceptor : DbCommandInterceptor
{
    public ConcurrentQueue<string> Commands { get; } = new();

    public void Clear()
    {
        while (Commands.TryDequeue(out _)) { }
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Commands.Enqueue(command.CommandText);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Commands.Enqueue(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

public sealed class CerebroWebFactory : WebApplicationFactory<Program>, IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"cerebro_test_{Guid.NewGuid():N}.db");

    public SqlCaptureInterceptor SqlCapture { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:SqliteConnection", $"Data Source={_dbPath}");
        builder.UseSetting("AdminSeed:Email", "admin@cerebro.local");
        builder.UseSetting("AdminSeed:Password", "Admin@1234");
        builder.UseSetting("AiService:ApiKey", "YOUR_OPENROUTER_API_KEY_HERE");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlite($"Data Source={_dbPath}").AddInterceptors(SqlCapture));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { /* ignore locked temp file cleanup */ }
        }
    }
}

public class IntegrationTests : IClassFixture<CerebroWebFactory>
{
    private readonly CerebroWebFactory _factory;

    public IntegrationTests(CerebroWebFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

    private static string ExtractAntiForgeryToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "Could not find __RequestVerificationToken in HTML response.");
        return match.Groups[1].Value;
    }

    private async Task LoginAsync(HttpClient client, string email, string password)
    {
        var loginPage = await client.GetStringAsync("/Account/Login");
        var token = ExtractAntiForgeryToken(loginPage);
        var resp = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = password,
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
    }

    [Fact]
    public async Task HealthEndpoint_Returns200Healthy()
    {
        var client = _factory.CreateClient();
        var resp = await client.GetAsync("/health");
        var body = await resp.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("Healthy", body);
    }

    [Fact]
    public async Task SecurityHeaders_PresentOnHomeResponse()
    {
        var client = _factory.CreateClient();
        var resp = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("nosniff", resp.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", resp.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", resp.Headers.GetValues("Referrer-Policy").Single());
        Assert.True(resp.Headers.Contains("Content-Security-Policy"));
        Assert.True(resp.Headers.Contains("Permissions-Policy"));
    }

    [Fact]
    public async Task AdminPage_Unauthenticated_RedirectsToLogin()
    {
        var client = CreateNoRedirectClient();
        var resp = await client.GetAsync("/Admin");

        Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        Assert.Contains("/Account/Login", resp.Headers.Location?.ToString());
    }

    [Fact]
    public async Task AdminPage_AuthenticatedAsAdmin_Returns200()
    {
        var client = CreateNoRedirectClient();
        await LoginAsync(client, "admin@cerebro.local", "Admin@1234");

        var resp = await client.GetAsync("/Admin");
        var html = await resp.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Contains("Administrator Dashboard", html);
    }

    [Fact]
    public async Task AdminPage_AuthenticatedAsStudent_RedirectsToAccessDenied()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>();
            if (await userManager.FindByEmailAsync("student1@cerebro.local") == null)
            {
                var res = await userManager.CreateAsync(new ApplicationUser
                {
                    UserName = "student1@cerebro.local",
                    Email = "student1@cerebro.local",
                    EmailConfirmed = true
                }, "Student@1234");
                Assert.True(res.Succeeded);
            }
        }

        var client = CreateNoRedirectClient();
        await LoginAsync(client, "student1@cerebro.local", "Student@1234");

        var resp = await client.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        Assert.Contains("/Account/AccessDenied", resp.Headers.Location?.ToString());
    }

    [Fact]
    public async Task ChatPost_WithoutCsrfToken_Returns400()
    {
        var client = _factory.CreateClient();
        var resp = await client.PostAsync(
            "/Chat/1?handler=SendMessage",
            new StringContent("{\"message\":\"hello\"}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task ProtectedPages_Anonymous_DoNotLeakDataAndReturnNotFound()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Chat/9999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/TakeQuiz/9999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/ReviewQuiz/9999")).StatusCode);
    }

    [Fact]
    public async Task HistoryPage_Anonymous_LoadsWithoutCreatingGuestDbRow()
    {
        int usersBefore;
        using (var scope = _factory.Services.CreateScope())
            usersBefore = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.CountAsync();

        var client = _factory.CreateClient();
        var resp = await client.GetAsync("/History");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        int usersAfter;
        using (var scope = _factory.Services.CreateScope())
            usersAfter = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.CountAsync();

        Assert.Equal(usersBefore, usersAfter);
    }

    [Fact]
    public async Task Idor_StudentCannotAccessOrChatWithAdminDocument()
    {
        int adminDocId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>();
            var admin = await userManager.FindByEmailAsync("admin@cerebro.local");
            Assert.NotNull(admin);

            var doc = new StudyDocument
            {
                UserId = admin.Id,
                FileName = "admin-secret.txt",
                ContentType = "text/plain",
                FileSizeKB = 1,
                ExtractedText = "Secret study notes"
            };
            db.StudyDocuments.Add(doc);
            await db.SaveChangesAsync();
            adminDocId = doc.Id;

            if (await userManager.FindByEmailAsync("student2@cerebro.local") == null)
            {
                await userManager.CreateAsync(new ApplicationUser
                {
                    UserName = "student2@cerebro.local",
                    Email = "student2@cerebro.local",
                    EmailConfirmed = true
                }, "Student@1234");
            }
        }

        var client = CreateNoRedirectClient();
        await LoginAsync(client, "student2@cerebro.local", "Student@1234");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Chat/{adminDocId}")).StatusCode);

        var homeHtml = await client.GetStringAsync("/");
        var token = ExtractAntiForgeryToken(homeHtml);
        var req = new HttpRequestMessage(HttpMethod.Post, $"/Chat/{adminDocId}?handler=SendMessage")
        {
            Content = new StringContent("{\"message\":\"leak it\"}", Encoding.UTF8, "application/json")
        };
        req.Headers.Add("RequestVerificationToken", token);

        var postResp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.NotFound, postResp.StatusCode);
    }

    [Fact]
    public async Task HistoryPage_ProjectionSucceedsWithLargeBlobDocument()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>();
            var admin = await userManager.FindByEmailAsync("admin@cerebro.local");
            Assert.NotNull(admin);

            var doc = new StudyDocument
            {
                UserId = admin.Id,
                FileName = "large-notes.txt",
                ContentType = "text/plain",
                FileSizeKB = 500,
                ExtractedText = new string('X', 500_000)
            };
            var quiz = new Quiz
            {
                Document = doc,
                CreatedByUserId = admin.Id,
                Title = "Projected Quiz",
                ModelUsed = "openrouter/free"
            };
            db.Quizzes.Add(quiz);
            await db.SaveChangesAsync();
        }

        var client = CreateNoRedirectClient();
        await LoginAsync(client, "admin@cerebro.local", "Admin@1234");

        _factory.SqlCapture.Clear();
        var resp = await client.GetAsync("/History");
        var html = await resp.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Contains("Projected Quiz", html);
        Assert.Contains("large-notes.txt", html);

        var executedSql = _factory.SqlCapture.Commands.ToArray();
        Assert.NotEmpty(executedSql);
        Assert.DoesNotContain(executedSql, sql => sql.Contains("ExtractedText", StringComparison.OrdinalIgnoreCase));
    }
}
