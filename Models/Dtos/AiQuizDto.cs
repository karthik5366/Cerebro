using System.Text.Json.Serialization;

namespace Cerebro.Models.Dtos;

public class AiQuizDto
{
    [JsonPropertyName("title")] public string Title { get; set; } = "Practice Assessment";
    [JsonPropertyName("questions")] public List<AiQuestionDto> Questions { get; set; } = new();
}

public class AiQuestionDto
{
    [JsonPropertyName("questionText")] public string QuestionText { get; set; } = string.Empty;
    [JsonPropertyName("optionA")] public string OptionA { get; set; } = string.Empty;
    [JsonPropertyName("optionB")] public string OptionB { get; set; } = string.Empty;
    [JsonPropertyName("optionC")] public string OptionC { get; set; } = string.Empty;
    [JsonPropertyName("optionD")] public string OptionD { get; set; } = string.Empty;
    [JsonPropertyName("correctOption")] public string CorrectOption { get; set; } = "A";
    [JsonPropertyName("explanation")] public string Explanation { get; set; } = string.Empty;
}
