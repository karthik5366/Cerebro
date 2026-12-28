using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;

namespace Cerebro.Models;

public class ApplicationUser : IdentityUser
{
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public virtual ICollection<StudyDocument> Documents { get; set; } = new List<StudyDocument>();
    public virtual ICollection<Quiz> CreatedQuizzes { get; set; } = new List<Quiz>();
    public virtual ICollection<QuizAttempt> QuizAttempts { get; set; } = new List<QuizAttempt>();
    public virtual ICollection<TokenLog> TokenLogs { get; set; } = new List<TokenLog>();
}

[Table("StudyDocuments")]
public class StudyDocument
{
    [Key] public int Id { get; set; }
    [Required] public string UserId { get; set; } = string.Empty;
    public virtual ApplicationUser User { get; set; } = null!;
    [MaxLength(255)] public string FileName { get; set; } = string.Empty;
    [MaxLength(100)] public string ContentType { get; set; } = string.Empty;
    public int FileSizeKB { get; set; }
    public string ExtractedText { get; set; } = string.Empty;
    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
    public virtual ICollection<Quiz> Quizzes { get; set; } = new List<Quiz>();
}

[Table("Quizzes")]
public class Quiz
{
    [Key] public int Id { get; set; }
    public int DocumentId { get; set; }
    public virtual StudyDocument Document { get; set; } = null!;
    [Required] public string CreatedByUserId { get; set; } = string.Empty;
    public virtual ApplicationUser CreatedByUser { get; set; } = null!;
    [MaxLength(200)] public string Title { get; set; } = string.Empty;
    [MaxLength(100)] public string ModelUsed { get; set; } = "openrouter/free";
    public int PromptTokensUsed { get; set; }
    public int CompletionTokensUsed { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public virtual ICollection<Question> Questions { get; set; } = new List<Question>();
    public virtual ICollection<QuizAttempt> QuizAttempts { get; set; } = new List<QuizAttempt>();
}

[Table("Questions")]
public class Question
{
    [Key] public int Id { get; set; }
    public int QuizId { get; set; }
    public virtual Quiz Quiz { get; set; } = null!;
    public byte OrderIndex { get; set; }
    [MaxLength(1000)] public string QuestionText { get; set; } = string.Empty;
    [MaxLength(500)] public string OptionA { get; set; } = string.Empty;
    [MaxLength(500)] public string OptionB { get; set; } = string.Empty;
    [MaxLength(500)] public string OptionC { get; set; } = string.Empty;
    [MaxLength(500)] public string OptionD { get; set; } = string.Empty;
    [MaxLength(1)] public string CorrectOption { get; set; } = string.Empty;
    [MaxLength(1000)] public string? Explanation { get; set; }
}

[Table("QuizAttempts")]
public class QuizAttempt
{
    [Key] public int Id { get; set; }
    public int QuizId { get; set; }
    public virtual Quiz Quiz { get; set; } = null!;
    [Required] public string StudentId { get; set; } = string.Empty;
    public virtual ApplicationUser Student { get; set; } = null!;
    public byte TotalQuestions { get; set; } = 5;
    public byte CorrectAnswers { get; set; }
    [Column(TypeName = "decimal(5,2)")] public decimal ScorePercentage { get; set; }
    public string SubmittedAnswersJson { get; set; } = "{}";
    public DateTime CompletedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("TokenLogs")]
public class TokenLog
{
    [Key] public long Id { get; set; }
    [Required] public string UserId { get; set; } = string.Empty;
    public virtual ApplicationUser User { get; set; } = null!;
    [MaxLength(100)] public string ModelName { get; set; } = string.Empty;
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}
