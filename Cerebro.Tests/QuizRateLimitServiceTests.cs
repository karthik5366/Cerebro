using Cerebro.Services;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace Cerebro.Tests;

public class QuizRateLimitServiceTests : IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    private QuizRateLimitService CreateService(TimeSpan? cooldown = null) =>
        new(_cache, cooldown ?? TimeSpan.FromMinutes(5));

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
    public void TryAcquire_DifferentUser_Allowed()
    {
        var svc = CreateService();
        Assert.True(svc.TryAcquire("user_a", out _));
        Assert.True(svc.TryAcquire("user_b", out _));
    }

    [Fact]
    public async Task TryAcquire_AllowedAgainAfterCooldown()
    {
        var svc = CreateService(TimeSpan.FromMilliseconds(100));
        Assert.True(svc.TryAcquire("user_a", out _));
        Assert.False(svc.TryAcquire("user_a", out _));

        await Task.Delay(200);

        Assert.True(svc.TryAcquire("user_a", out _));
    }

    public void Dispose() => _cache.Dispose();
}
