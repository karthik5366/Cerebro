using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cerebro.Tests;

public class GuestCleanupServiceTests
{
    [Fact]
    public async Task CleanupStaleGuestsAsync_DeletesStaleGuestAndChildren_PreservesFreshGuestAndRegisteredUsers()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var staleGuest = new ApplicationUser
        {
            Id = "guest_stale001",
            UserName = "guest_stale001",
            Email = "guest_stale001@cerebro.local",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-10)
        };
        var freshGuest = new ApplicationUser
        {
            Id = "guest_fresh001",
            UserName = "guest_fresh001",
            Email = "guest_fresh001@cerebro.local",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1)
        };
        var registeredUser = new ApplicationUser
        {
            Id = "reg_user001",
            UserName = "student@cerebro.local",
            Email = "student@cerebro.local",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-30)
        };
        db.Users.AddRange(staleGuest, freshGuest, registeredUser);

        var staleDoc = new StudyDocument { UserId = staleGuest.Id, FileName = "stale.txt", ExtractedText = "stale notes" };
        var freshDoc = new StudyDocument { UserId = freshGuest.Id, FileName = "fresh.txt", ExtractedText = "fresh notes" };
        var regDoc = new StudyDocument { UserId = registeredUser.Id, FileName = "reg.txt", ExtractedText = "reg notes" };
        db.StudyDocuments.AddRange(staleDoc, freshDoc, regDoc);
        await db.SaveChangesAsync();

        var staleQuiz = new Quiz { DocumentId = staleDoc.Id, CreatedByUserId = staleGuest.Id, Title = "Stale Quiz" };
        var freshQuiz = new Quiz { DocumentId = freshDoc.Id, CreatedByUserId = freshGuest.Id, Title = "Fresh Quiz" };
        var regQuiz = new Quiz { DocumentId = regDoc.Id, CreatedByUserId = registeredUser.Id, Title = "Reg Quiz" };
        db.Quizzes.AddRange(staleQuiz, freshQuiz, regQuiz);
        await db.SaveChangesAsync();

        db.Questions.Add(new Question
        {
            QuizId = staleQuiz.Id,
            QuestionText = "Q1?",
            OptionA = "A",
            OptionB = "B",
            OptionC = "C",
            OptionD = "D",
            CorrectOption = "A"
        });

        db.QuizAttempts.AddRange(
            new QuizAttempt { QuizId = staleQuiz.Id, StudentId = staleGuest.Id, CorrectAnswers = 1, TotalQuestions = 1, ScorePercentage = 100m },
            // Registered user attempted stale guest's quiz — Restrict FK must still be deleted cleanly
            new QuizAttempt { QuizId = staleQuiz.Id, StudentId = registeredUser.Id, CorrectAnswers = 1, TotalQuestions = 1, ScorePercentage = 100m },
            new QuizAttempt { QuizId = freshQuiz.Id, StudentId = freshGuest.Id, CorrectAnswers = 1, TotalQuestions = 1, ScorePercentage = 100m },
            new QuizAttempt { QuizId = regQuiz.Id, StudentId = registeredUser.Id, CorrectAnswers = 1, TotalQuestions = 1, ScorePercentage = 100m }
        );

        db.TokenLogs.AddRange(
            new TokenLog { UserId = staleGuest.Id, ModelName = "openrouter/free", PromptTokens = 60, CompletionTokens = 40 },
            new TokenLog { UserId = freshGuest.Id, ModelName = "openrouter/free", PromptTokens = 30, CompletionTokens = 20 },
            new TokenLog { UserId = registeredUser.Id, ModelName = "openrouter/free", PromptTokens = 15, CompletionTokens = 10 }
        );
        await db.SaveChangesAsync();

        var deletedCount = await GuestCleanupService.CleanupStaleGuestsAsync(db);

        Assert.Equal(1, deletedCount);
        Assert.Equal(new[] { "guest_fresh001", "reg_user001" }, await db.Users.OrderBy(u => u.Id).Select(u => u.Id).ToListAsync());
        Assert.Equal(new[] { "fresh.txt", "reg.txt" }, await db.StudyDocuments.OrderBy(d => d.FileName).Select(d => d.FileName).ToListAsync());
        Assert.Equal(new[] { "Fresh Quiz", "Reg Quiz" }, await db.Quizzes.OrderBy(q => q.Title).Select(q => q.Title).ToListAsync());
        Assert.Empty(await db.Questions.ToListAsync());
        Assert.Equal(2, await db.QuizAttempts.CountAsync());
        Assert.Equal(2, await db.TokenLogs.CountAsync());
    }
}
