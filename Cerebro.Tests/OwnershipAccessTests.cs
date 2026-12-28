using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cerebro.Tests;

public class OwnershipAccessTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ApplicationDbContext _db;
    private readonly DocumentAccessService _access;

    public OwnershipAccessTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(_connection)
            .Options;
        _db = new ApplicationDbContext(options);
        _db.Database.EnsureCreated();
        _access = new DocumentAccessService(_db);
    }

    [Fact]
    public async Task OtherUsersDocument_IsNotVisible()
    {
        _db.Users.AddRange(
            new ApplicationUser { Id = "user_alice", UserName = "alice@test.com" },
            new ApplicationUser { Id = "user_bob", UserName = "bob@test.com" });
        var doc = new StudyDocument
        {
            UserId = "user_alice",
            FileName = "notes.pdf",
            ContentType = "application/pdf",
            FileSizeKB = 10,
            ExtractedText = "content"
        };
        _db.StudyDocuments.Add(doc);
        await _db.SaveChangesAsync();

        var forAlice = await _access.GetOwnedDocumentAsync(doc.Id, "user_alice");
        var forBob = await _access.GetOwnedDocumentAsync(doc.Id, "user_bob");

        Assert.NotNull(forAlice);
        Assert.Null(forBob);
    }

    [Fact]
    public async Task OtherUsersQuiz_IsNotVisible()
    {
        _db.Users.Add(new ApplicationUser { Id = "user_alice", UserName = "alice@test.com" });
        var doc = new StudyDocument
        {
            UserId = "user_alice",
            FileName = "n.txt",
            ContentType = "text/plain",
            FileSizeKB = 1,
            ExtractedText = "t"
        };
        _db.StudyDocuments.Add(doc);
        var quiz = new Quiz
        {
            Document = doc,
            CreatedByUserId = "user_alice",
            Title = "Q",
            ModelUsed = "m"
        };
        _db.Quizzes.Add(quiz);
        await _db.SaveChangesAsync();

        var forOwner = await _access.GetOwnedQuizAsync(quiz.Id, "user_alice");
        var forStranger = await _access.GetOwnedQuizAsync(quiz.Id, "user_bob");

        Assert.NotNull(forOwner);
        Assert.Null(forStranger);
    }

    [Fact]
    public async Task OtherUsersAttempt_IsNotVisible()
    {
        _db.Users.AddRange(
            new ApplicationUser { Id = "user_alice", UserName = "alice@test.com" },
            new ApplicationUser { Id = "user_bob", UserName = "bob@test.com" });
        var doc = new StudyDocument
        {
            UserId = "user_alice",
            FileName = "n.txt",
            ContentType = "text/plain",
            FileSizeKB = 1,
            ExtractedText = "t"
        };
        _db.StudyDocuments.Add(doc);
        var quiz = new Quiz
        {
            Document = doc,
            CreatedByUserId = "user_alice",
            Title = "Q",
            ModelUsed = "m"
        };
        _db.Quizzes.Add(quiz);
        var attempt = new QuizAttempt
        {
            Quiz = quiz,
            StudentId = "user_alice",
            TotalQuestions = 5,
            CorrectAnswers = 3
        };
        _db.QuizAttempts.Add(attempt);
        await _db.SaveChangesAsync();

        var forOwner = await _access.GetOwnedAttemptAsync(attempt.Id, "user_alice");
        var forStranger = await _access.GetOwnedAttemptAsync(attempt.Id, "user_bob");

        Assert.NotNull(forOwner);
        Assert.Null(forStranger);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyUserId_ReturnsNullForAllOwnershipChecks(string emptyUserId)
    {
        Assert.Null(await _access.GetOwnedDocumentAsync(1, emptyUserId));
        Assert.Null(await _access.GetOwnedQuizAsync(1, emptyUserId));
        Assert.Null(await _access.GetOwnedAttemptAsync(1, emptyUserId));
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
