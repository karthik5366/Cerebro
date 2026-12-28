using Cerebro.Services;
using Xunit;

namespace Cerebro.Tests;

public class QuizRateLimitServiceTests
{
    private static QuizRateLimitService CreateService(TimeSpan? cooldown = null, Func<DateTimeOffset>? utcNow = null) =>
        new(cooldown ?? TimeSpan.FromMinutes(5), utcNow);

    [Fact]
    public void TryAcquire_FirstAcquire_Allowed()
    {
        var svc = CreateService();
        Assert.True(svc.TryAcquire("user_a", out var message));
        Assert.Equal(string.Empty, message);
    }

    [Fact]
    public void TryAcquire_SecondWithinCooldown_BlockedWithMessage()
    {
        var svc = CreateService();
        Assert.True(svc.TryAcquire("user_a", out _));

        var allowed = svc.TryAcquire("user_a", out var message);

        Assert.False(allowed);
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.Contains("wait", message);
    }

    [Fact]
    public void TryAcquire_RemainingOver60Seconds_UsesTotalSecondsCeiling()
    {
        var now = DateTimeOffset.UtcNow;
        var svc = CreateService(TimeSpan.FromSeconds(95), () => now);
        Assert.True(svc.TryAcquire("user_a", "quizgen", TimeSpan.FromSeconds(95), out _, out _));

        now = now.AddSeconds(10);
        Assert.False(svc.TryAcquire("user_a", "quizgen", TimeSpan.FromSeconds(95), out var retryAfter, out var message));
        Assert.Equal(85, retryAfter);
        Assert.Contains("85s", message);
    }

    [Fact]
    public void TryAcquire_DifferentUser_Allowed()
    {
        var svc = CreateService();
        Assert.True(svc.TryAcquire("user_a", out _));
        Assert.True(svc.TryAcquire("user_b", out _));
    }

    [Fact]
    public void TryAcquire_ChatAndQuizBuckets_AreIndependent()
    {
        var svc = CreateService(TimeSpan.FromMinutes(1));
        Assert.True(svc.TryAcquire("user_a", "quizgen", TimeSpan.FromMinutes(1), out _, out _));
        Assert.True(svc.TryAcquire("user_a", "chat", TimeSpan.FromSeconds(3), out _, out _));
        Assert.False(svc.TryAcquire("user_a", "quizgen", TimeSpan.FromMinutes(1), out _, out _));
        Assert.False(svc.TryAcquire("user_a", "chat", TimeSpan.FromSeconds(3), out _, out _));
    }

    [Fact]
    public void TryAcquire_ConcurrentRequests_ExactlyOneWins()
    {
        var svc = CreateService(TimeSpan.FromMinutes(5));
        int wins = 0;

        Parallel.For(0, 50, _ =>
        {
            if (svc.TryAcquire("race_user", out string _))
                Interlocked.Increment(ref wins);
        });

        Assert.Equal(1, wins);
    }

    [Fact]
    public void TryAcquire_AllowedAgainAfterCooldown()
    {
        var now = DateTimeOffset.UtcNow;
        var svc = CreateService(TimeSpan.FromSeconds(30), () => now);
        Assert.True(svc.TryAcquire("user_a", out _));
        Assert.False(svc.TryAcquire("user_a", out _));

        now = now.AddSeconds(31);

        Assert.True(svc.TryAcquire("user_a", out _));
    }
}
