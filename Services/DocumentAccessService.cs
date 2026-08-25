using Microsoft.EntityFrameworkCore;
using Cerebro.Data;
using Cerebro.Models;

namespace Cerebro.Services;

public interface IDocumentAccessService
{
    Task<StudyDocument?> GetOwnedDocumentAsync(int documentId, string userId);
    Task<Quiz?> GetOwnedQuizAsync(int quizId, string userId);
    Task<QuizAttempt?> GetOwnedAttemptAsync(int attemptId, string userId);
}

public class DocumentAccessService : IDocumentAccessService
{
    private readonly ApplicationDbContext _db;
    public DocumentAccessService(ApplicationDbContext db) => _db = db;

    public Task<StudyDocument?> GetOwnedDocumentAsync(int documentId, string userId) =>
        _db.StudyDocuments.FirstOrDefaultAsync(d => d.Id == documentId && d.UserId == userId);

    public Task<Quiz?> GetOwnedQuizAsync(int quizId, string userId) =>
        _db.Quizzes
            .Include(q => q.Document)
            .Include(q => q.Questions.OrderBy(x => x.OrderIndex))
            .FirstOrDefaultAsync(q => q.Id == quizId && q.CreatedByUserId == userId);

    public Task<QuizAttempt?> GetOwnedAttemptAsync(int attemptId, string userId) =>
        _db.QuizAttempts
            .Include(a => a.Quiz)
            .ThenInclude(q => q.Questions.OrderBy(x => x.OrderIndex))
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.StudentId == userId);
}
