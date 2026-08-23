using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Cerebro.Models;

namespace Cerebro.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

    public DbSet<StudyDocument> StudyDocuments => Set<StudyDocument>();
    public DbSet<Quiz> Quizzes => Set<Quiz>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<QuizAttempt> QuizAttempts => Set<QuizAttempt>();
    public DbSet<TokenLog> TokenLogs => Set<TokenLog>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // 1. StudyDocument -> User
        builder.Entity<StudyDocument>()
            .HasOne(d => d.User)
            .WithMany(u => u.Documents)
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // 2. Quiz -> Document
        builder.Entity<Quiz>()
            .HasOne(q => q.Document)
            .WithMany(d => d.Quizzes)
            .HasForeignKey(q => q.DocumentId)
            .OnDelete(DeleteBehavior.Restrict);

        // 3. Quiz -> User
        builder.Entity<Quiz>()
            .HasOne(q => q.CreatedByUser)
            .WithMany(u => u.CreatedQuizzes)
            .HasForeignKey(q => q.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        // 4. Question -> Quiz
        builder.Entity<Question>()
            .HasOne(q => q.Quiz)
            .WithMany(qz => qz.Questions)
            .HasForeignKey(q => q.QuizId)
            .OnDelete(DeleteBehavior.Cascade);

        // 5. QuizAttempt -> Quiz (Fix: Changed to Restrict to prevent cascade cycles)
        builder.Entity<QuizAttempt>()
            .HasOne(qa => qa.Quiz)
            .WithMany(q => q.QuizAttempts)
            .HasForeignKey(qa => qa.QuizId)
            .OnDelete(DeleteBehavior.Restrict);

        // 6. QuizAttempt -> Student (Fix: Changed to Restrict)
        builder.Entity<QuizAttempt>()
            .HasOne(qa => qa.Student)
            .WithMany(u => u.QuizAttempts)
            .HasForeignKey(qa => qa.StudentId)
            .OnDelete(DeleteBehavior.Restrict);

        // 7. TokenLog -> User
        builder.Entity<TokenLog>()
            .HasOne(t => t.User)
            .WithMany(u => u.TokenLogs)
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}