using System.Collections.Concurrent;

namespace Cerebro.Services;

public interface IQuizRateLimitService
{
    bool TryAcquire(string userId, out string message);
    bool TryAcquire(string userId, string bucket, TimeSpan cooldown, out int retryAfterSeconds, out string message);
}

public sealed class QuizRateLimitService : IQuizRateLimitService
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastAcquired = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _locks = new(StringComparer.Ordinal);
    private readonly TimeSpan _defaultCooldown;
    private readonly Func<DateTimeOffset> _utcNow;

    public QuizRateLimitService(TimeSpan? cooldown = null, Func<DateTimeOffset>? utcNow = null)
    {
        _defaultCooldown = cooldown ?? TimeSpan.FromSeconds(30);
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public bool TryAcquire(string userId, out string message) =>
        TryAcquire(userId, "quizgen", _defaultCooldown, out _, out message);

    public bool TryAcquire(string userId, string bucket, TimeSpan cooldown, out int retryAfterSeconds, out string message)
    {
        retryAfterSeconds = 0;
        message = string.Empty;

        if (cooldown <= TimeSpan.Zero)
            return true;

        var key = $"{bucket}:{userId}";
        var keyLock = _locks.GetOrAdd(key, _ => new object());

        lock (keyLock)
        {
            var now = _utcNow();
            if (_lastAcquired.TryGetValue(key, out var lastRun))
            {
                var remaining = cooldown - (now - lastRun);
                if (remaining > TimeSpan.Zero)
                {
                    retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
                    var label = string.Equals(bucket, "chat", StringComparison.OrdinalIgnoreCase)
                        ? "sending another message"
                        : "generating another quiz";
                    message = $"⏳ Please wait {retryAfterSeconds}s before {label}.";
                    return false;
                }
            }

            _lastAcquired[key] = now;
            PruneStaleEntriesIfNeeded(now);
            return true;
        }
    }

    private void PruneStaleEntriesIfNeeded(DateTimeOffset now)
    {
        if (_lastAcquired.Count < 1000)
            return;

        var cutoff = now - TimeSpan.FromHours(1);
        foreach (var pair in _lastAcquired)
        {
            // Keep _locks entries intact so concurrent callers can never acquire distinct lock objects for the same key.
            if (pair.Value < cutoff)
                _lastAcquired.TryRemove(pair);
        }
    }
}
