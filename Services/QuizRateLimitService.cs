using Microsoft.Extensions.Caching.Memory;

namespace Cerebro.Services;

public interface IQuizRateLimitService
{
    bool TryAcquire(string userId, out string message);
}

public class QuizRateLimitService : IQuizRateLimitService
{
    private readonly IMemoryCache _cache;
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);

    public QuizRateLimitService(IMemoryCache cache) => _cache = cache;

    public bool TryAcquire(string userId, out string message)
    {
        message = string.Empty;
        var key = $"quizgen:{userId}";

        if (_cache.TryGetValue(key, out DateTime lastRun))
        {
            var remaining = Cooldown - (DateTime.UtcNow - lastRun);
            if (remaining > TimeSpan.Zero)
            {
                message = $"⏳ Please wait {remaining.Seconds + 1}s before generating another quiz.";
                return false;
            }
        }

        _cache.Set(key, DateTime.UtcNow, Cooldown);
        return true;
    }
}
