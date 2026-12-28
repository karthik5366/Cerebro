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
        var questions = new List<Question>
        {
            new() { Id = 1, CorrectOption = "A" },
            new() { Id = 2, CorrectOption = "C" }
        };
        var answers = new Dictionary<int, string> { { 1, "A" }, { 2, "C" } };

        var (correct, pct) = _gradingService.Grade(questions, answers);

        Assert.Equal(2, correct);
        Assert.Equal(100.00m, pct);
    }

    [Fact]
    public void Grade_AllIncorrectAnswers_ReturnsZeroPercent()
    {
        var questions = new List<Question>
        {
            new() { Id = 1, CorrectOption = "A" },
            new() { Id = 2, CorrectOption = "B" }
        };
        var answers = new Dictionary<int, string> { { 1, "D" }, { 2, "C" } };

        var (correct, pct) = _gradingService.Grade(questions, answers);

        Assert.Equal(0, correct);
        Assert.Equal(0.00m, pct);
    }

    [Fact]
    public void Grade_PartialSubmissions_CalculatesCorrectly()
    {
        var questions = new List<Question>
        {
            new() { Id = 1, CorrectOption = "A" },
            new() { Id = 2, CorrectOption = "B" },
            new() { Id = 3, CorrectOption = "C" },
            new() { Id = 4, CorrectOption = "D" }
        };
        var answers = new Dictionary<int, string> { { 1, "A" }, { 2, "C" } };

        var (correct, pct) = _gradingService.Grade(questions, answers);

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

    [Fact]
    public void Grade_NullAnswersOrNullCorrectOption_DoesNotThrow()
    {
        var questions = new List<Question>
        {
            new() { Id = 1, CorrectOption = null! },
            new() { Id = 2, CorrectOption = "B" }
        };
        var answers = new Dictionary<int, string> { { 1, "A" }, { 2, null! } };

        var (correct1, pct1) = _gradingService.Grade(questions, answers);
        var (correct2, pct2) = _gradingService.Grade(questions, null);

        Assert.Equal(0, correct1);
        Assert.Equal(0m, pct1);
        Assert.Equal(0, correct2);
        Assert.Equal(0m, pct2);
    }
}
