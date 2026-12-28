using Cerebro.Data;
using Cerebro.Models;
using Microsoft.EntityFrameworkCore;

namespace Cerebro.Services;

public interface IDocumentAccessService
{
    Task<StudyDocument?> GetOwnedDocumentAsync(int documentId, string userId);
    Task<Quiz?> GetOwnedQuizAsync(int quizId, string userId);
    Task<QuizAttempt?> GetOwnedAttemptAsync(int attemptId, string userId);
}

public sealed class DocumentAccessService : IDocumentAccessService
{
    private readonly ApplicationDbContext _db;

    public DocumentAccessService(ApplicationDbContext db) => _db = db;

    public Task<StudyDocument?> GetOwnedDocumentAsync(int documentId, string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return Task.FromResult<StudyDocument?>(null);

        return _db.StudyDocuments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.UserId == userId);
    }

    public Task<Quiz?> GetOwnedQuizAsync(int quizId, string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return Task.FromResult<Quiz?>(null);

        return _db.Quizzes
            .AsNoTracking()
            .Include(q => q.Document)
            .Include(q => q.Questions.OrderBy(x => x.OrderIndex))
            .FirstOrDefaultAsync(q => q.Id == quizId && q.CreatedByUserId == userId);
    }

    public Task<QuizAttempt?> GetOwnedAttemptAsync(int attemptId, string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return Task.FromResult<QuizAttempt?>(null);

        return _db.QuizAttempts
            .Include(a => a.Quiz)
            .ThenInclude(q => q.Questions.OrderBy(x => x.OrderIndex))
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.StudentId == userId);
    }
}
