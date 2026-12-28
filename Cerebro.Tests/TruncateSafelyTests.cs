using Cerebro.Services;
using Xunit;

namespace Cerebro.Tests;

public class TruncateSafelyTests
{
    [Fact]
    public void ShortText_ReturnedUnchanged()
    {
        var input = "short study notes";
        Assert.Equal(input, AiQuizService.TruncateSafely(input, 25000));
    }

    [Fact]
    public void LongText_TruncatedAtSentenceBoundary_WithMarker()
    {
        var input = string.Concat(Enumerable.Repeat("This is a sentence. ", 3000)); // ~54k chars
        var result = AiQuizService.TruncateSafely(input, 25000);
        Assert.True(result.Length <= 25000);
        Assert.StartsWith("This is a sentence.", result);
        Assert.Contains("[...Notice: Additional material truncated", result);
    }

    [Fact]
    public void NoPunctuation_FallsBackToHardCut()
    {
        var input = new string('A', 40000);
        var result = AiQuizService.TruncateSafely(input, 25000);
        Assert.True(result.Length <= 25000);
        Assert.Contains("[...Notice:", result);
    }

    [Theory]
    [InlineData("```json\n{\"a\":1}\n```", "{\"a\":1}")]
    [InlineData("```\n{\"a\":1}\n```", "{\"a\":1}")]
    [InlineData("Here is your JSON:\n{\"a\":1}\nHope this helps!", "{\"a\":1}")]
    [InlineData("{\"a\":1}", "{\"a\":1}")]
    [InlineData("", "")]
    public void StripMarkdownFences_HandlesAllVariants(string input, string expected)
    {
        Assert.Equal(expected, AiQuizService.StripMarkdownFences(input));
    }
}
