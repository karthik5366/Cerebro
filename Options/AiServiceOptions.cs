using System.ComponentModel.DataAnnotations;

namespace Cerebro.Options;

public sealed class AiServiceOptions
{
    public const string SectionName = "AiService";

    [Required, Url]
    public string Endpoint { get; set; } = "https://openrouter.ai/api/v1/chat/completions";

    [Required, MinLength(1)]
    public string ModelId { get; set; } = "openrouter/free";

    [Required, MinLength(1)]
    public string VisionModelId { get; set; } = "meta-llama/llama-3.2-11b-vision-instruct:free";

    public string ApiKey { get; set; } = string.Empty;

    [Required]
    public string Referer { get; set; } = "http://localhost:5000";

    [Range(5, 300)]
    public int TimeoutSeconds { get; set; } = 60;

    [Range(0, 5)]
    public int MaxRetries { get; set; } = 1;

    [Range(0, 600)]
    public int QuizCooldownSeconds { get; set; } = 30;

    [Range(0, 600)]
    public int ChatCooldownSeconds { get; set; } = 3;

    public bool HasValidApiKey() =>
        !string.IsNullOrWhiteSpace(ApiKey)
        && !ApiKey.Contains("YOUR_OPENROUTER", StringComparison.OrdinalIgnoreCase)
        && !ApiKey.Contains("PASTE_", StringComparison.OrdinalIgnoreCase);
}
