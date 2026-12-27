using Microsoft.Extensions.Caching.Memory;

namespace Cerebro.Services;

public interface IQuizRateLimitService
{
    bool TryAcquire(string userId, out string message);
}

public class QuizRateLimitService : IQuizRateLimitService
{
    private readonly IMemoryCache _cache;
    private readonly TimeSpan _cooldown;

    public QuizRateLimitService(IMemoryCache cache, TimeSpan? cooldown = null)
    {
        _cache = cache;
        _cooldown = cooldown ?? TimeSpan.FromSeconds(30);
    }

    public bool TryAcquire(string userId, out string message)
    {
        message = string.Empty;
        var key = $"quizgen:{userId}";

        if (_cache.TryGetValue(key, out DateTime lastRun))
        {
            var remaining = _cooldown - (DateTime.UtcNow - lastRun);
            if (remaining > TimeSpan.Zero)
            {
                message = $"⏳ Please wait {remaining.Seconds + 1}s before generating another quiz.";
                return false;
            }
        }

        _cache.Set(key, DateTime.UtcNow, _cooldown);
        return true;
    }
}
