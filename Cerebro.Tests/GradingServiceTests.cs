using Cerebro.Models;
using Cerebro.Services;
using Xunit;

namespace Cerebro.Tests;

public class GradingServiceTests
{
    private readonly GradingService _gradingService = new();

    [Fact]
    public void Grade_AllCorrectAnswers_Returns100Percent()
    {
        // Arrange
        var questions = new List<Question>
        {
            new() { Id = 1, CorrectOption = "A" },
            new() { Id = 2, CorrectOption = "C" }
        };
        var answers = new Dictionary<int, string> { { 1, "A" }, { 2, "C" } };

        // Act
        var (correct, pct) = _gradingService.Grade(questions, answers);

        // Assert
        Assert.Equal(2, correct);
        Assert.Equal(100.00m, pct);
    }

    [Fact]
    public void Grade_AllIncorrectAnswers_ReturnsZeroPercent()
    {
        // Arrange
        var questions = new List<Question>
        {
            new() { Id = 1, CorrectOption = "A" },
            new() { Id = 2, CorrectOption = "B" }
        };
        var answers = new Dictionary<int, string> { { 1, "D" }, { 2, "C" } };

        // Act
        var (correct, pct) = _gradingService.Grade(questions, answers);

        // Assert
        Assert.Equal(0, correct);
        Assert.Equal(0.00m, pct);
    }

    [Fact]
    public void Grade_PartialSubmissions_CalculatesCorrectly()
    {
        // Arrange: 4 questions, only 2 answered (1 correct, 1 missing, 1 wrong)
        var questions = new List<Question>
        {
            new() { Id = 1, CorrectOption = "A" },
            new() { Id = 2, CorrectOption = "B" },
            new() { Id = 3, CorrectOption = "C" },
            new() { Id = 4, CorrectOption = "D" }
        };
        var answers = new Dictionary<int, string> { { 1, "A" }, { 2, "C" } };

        // Act
        var (correct, pct) = _gradingService.Grade(questions, answers);

        // Assert
        Assert.Equal(1, correct);
        Assert.Equal(25.00m, pct);
    }

    [Fact]
    public void Grade_LowercaseSubmission_MatchesUppercaseKey()
    {
        var questions = new List<Question>
        {
            new() { Id = 1, CorrectOption = "A" },
            new() { Id = 2, CorrectOption = "D" }
        };
        var answers = new Dictionary<int, string> { { 1, "a" }, { 2, "d" } };
        var (correct, pct) = _gradingService.Grade(questions, answers);
        Assert.Equal(2, correct);
        Assert.Equal(100.00m, pct);
    }
}