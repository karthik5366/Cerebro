using System.Net;
using System.Text;
using System.Text.Json;
using Cerebro.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Cerebro.Tests;

public class AiQuizServiceTests
{
    private static AiQuizService CreateService(HttpMessageHandler handler)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AiService:ApiKey"] = "test-key-123"
            })
            .Build();
        return new AiQuizService(new HttpClient(handler), config);
    }

    private static string BuildQuizJson(int count) => JsonSerializer.Serialize(new
    {
        title = "Test Quiz",
        questions = Enumerable.Range(1, count).Select(i => new
        {
            questionText = $"Question {i}?",
            optionA = "a", optionB = "b", optionC = "c", optionD = "d",
            correctOption = "A",
            explanation = "e"
        })
    });

    private static HttpResponseMessage OkResponse(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            choices = new[] { new { message = new { content } } },
            usage = new { prompt_tokens = 100, completion_tokens = 50 }
        }), Encoding.UTF8, "application/json")
    };

    private sealed class ScriptedHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        public int CallsMade { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = CallsMade < responses.Length ? responses[CallsMade] : responses.Last();
            CallsMade++;
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task GenerateQuiz_Success_ReturnsQuizTokensAndModel()
    {
        var handler = new ScriptedHandler(OkResponse(BuildQuizJson(5)));
        var svc = CreateService(handler);
        var result = await svc.GenerateQuizAsync("study text material", new List<string>(), 5);

        Assert.True(result.Success);
        Assert.Equal(5, result.Quiz!.Questions.Count);
        Assert.Equal(100, result.PromptTokens);
        Assert.Equal(50, result.CompletionTokens);
        Assert.Equal("openrouter/free", result.ModelUsed);
    }

    [Fact]
    public async Task GenerateQuiz_MarkdownFences_StrippedAndParsed()
    {
        var fenced = "```json\n" + BuildQuizJson(5) + "\n```";
        var handler = new ScriptedHandler(OkResponse(fenced));
        var result = await CreateService(handler).GenerateQuizAsync("text", new List<string>(), 5);
        Assert.True(result.Success);
    }

    [Fact]
    public async Task GenerateQuiz_RateLimit429_RetriesOnceAndSucceeds()
    {
        var rateLimited = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        { Content = new StringContent("rate limited") };
        var handler = new ScriptedHandler(rateLimited, OkResponse(BuildQuizJson(5)));
        var result = await CreateService(handler).GenerateQuizAsync("text", new List<string>(), 5);
        Assert.True(result.Success);
        Assert.Equal(2, handler.CallsMade);
    }

    [Fact]
    public async Task GenerateQuiz_Unauthorized401_FailsFastWithoutRetry()
    {
        var unauthorized = new HttpResponseMessage(HttpStatusCode.Unauthorized)
        { Content = new StringContent("bad key") };
        var handler = new ScriptedHandler(unauthorized);
        var result = await CreateService(handler).GenerateQuizAsync("text", new List<string>(), 5);
        Assert.False(result.Success);
        Assert.Equal(1, handler.CallsMade);
    }

    [Fact]
    public async Task GenerateQuiz_InsufficientQuestions_FailsAfterRetry()
    {
        var handler = new ScriptedHandler(OkResponse(BuildQuizJson(1)), OkResponse(BuildQuizJson(1)));
        var result = await CreateService(handler).GenerateQuizAsync("text", new List<string>(), 5);
        Assert.False(result.Success);
        Assert.Equal(2, handler.CallsMade);
    }

    [Fact]
    public async Task GenerateQuiz_MalformedJson_FailsGracefullyNoCrash()
    {
        var garbage = OkResponse("this is definitely not json");
        var handler = new ScriptedHandler(garbage, garbage);
        var result = await CreateService(handler).GenerateQuizAsync("text", new List<string>(), 5);
        Assert.False(result.Success);
        Assert.False(string.IsNullOrEmpty(result.ErrorMessage));
    }

    [Fact]
    public async Task GenerateQuiz_WithImagesHttp400_FallsBackToTextOnlyAndSucceeds()
    {
        var badRequest = new HttpResponseMessage(HttpStatusCode.BadRequest)
        { Content = new StringContent("vision model rejected image payload") };
        var handler = new ScriptedHandler(badRequest, OkResponse(BuildQuizJson(5)));
        var result = await CreateService(handler).GenerateQuizAsync(
            "text", new List<string> { "data:image/png;base64,AAAA" }, 5);

        Assert.True(result.Success);
        Assert.Equal(2, handler.CallsMade);
        // After fallback the images are cleared, so the text model is used.
        Assert.Equal("openrouter/free", result.ModelUsed);
        Assert.Equal(5, result.Quiz!.Questions.Count);
    }

    [Fact]
    public async Task GenerateQuiz_WithImages_UsesVisionFallbackModel()
    {
        var handler = new ScriptedHandler(OkResponse(BuildQuizJson(5)));
        var result = await CreateService(handler).GenerateQuizAsync(
            "text", new List<string> { "data:image/png;base64,AAAA" }, 5);
        Assert.True(result.Success);
        Assert.Equal("meta-llama/llama-3.2-11b-vision-instruct:free", result.ModelUsed);
    }
}
