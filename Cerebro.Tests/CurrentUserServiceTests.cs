using System.Security.Claims;
using System.Text;
using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Cerebro.Tests;

public class CurrentUserServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly DbContextOptions<ApplicationDbContext> _options;

    public CurrentUserServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"cerebro_user_test_{Guid.NewGuid():N}.db");
        _options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;
        using var db = new ApplicationDbContext(_options);
        db.Database.EnsureCreated();
    }

    private sealed class FakeSession : ISession
    {
        private readonly Dictionary<string, byte[]> _store = new();
        public bool IsAvailable => true;
        public string Id => "test-session";
        public IEnumerable<string> Keys => _store.Keys;
        public void Clear() => _store.Clear();
        public Task CommitAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task LoadAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void Remove(string key) => _store.Remove(key);
        public void Set(string key, byte[] value) => _store[key] = value;
        public bool TryGetValue(string key, out byte[] value) => _store.TryGetValue(key, out value!);
    }

    private static UserManager<ApplicationUser> CreateUserManagerMock()
    {
        var store = new Mock<IUserStore<ApplicationUser>>();
        return new UserManager<ApplicationUser>(
            store.Object,
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            new PasswordHasher<ApplicationUser>(),
            Array.Empty<IUserValidator<ApplicationUser>>(),
            Array.Empty<IPasswordValidator<ApplicationUser>>(),
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            services: null!,
            NullLogger<UserManager<ApplicationUser>>.Instance);
    }

    [Fact]
    public async Task GetCurrentUserId_ReadOnlyAnonymous_DoesNotCreateGuestRow()
    {
        using var db = new ApplicationDbContext(_options);
        var svc = new CurrentUserService(db, CreateUserManagerMock());
        var ctx = new DefaultHttpContext { Session = new FakeSession() };

        var id = await svc.GetCurrentUserIdAsync(new ClaimsPrincipal(new ClaimsIdentity()), ctx, createGuestIfMissing: false);

        Assert.Equal(string.Empty, id);
        Assert.Equal(0, await db.Users.CountAsync());
    }

    [Fact]
    public async Task GetCurrentUserId_ConcurrentGuestCreation_HandlesDuplicateKeyGracefully()
    {
        const string sharedGuestId = "guest_concurrent_test";
        var session1 = new FakeSession();
        session1.Set("GuestSessionId", Encoding.UTF8.GetBytes(sharedGuestId));
        var session2 = new FakeSession();
        session2.Set("GuestSessionId", Encoding.UTF8.GetBytes(sharedGuestId));

        await Task.WhenAll(
            Task.Run(async () =>
            {
                using var db = new ApplicationDbContext(_options);
                var svc = new CurrentUserService(db, CreateUserManagerMock());
                var ctx = new DefaultHttpContext { Session = session1 };
                var id = await svc.GetCurrentUserIdAsync(new ClaimsPrincipal(new ClaimsIdentity()), ctx);
                Assert.Equal(sharedGuestId, id);
            }),
            Task.Run(async () =>
            {
                using var db = new ApplicationDbContext(_options);
                var svc = new CurrentUserService(db, CreateUserManagerMock());
                var ctx = new DefaultHttpContext { Session = session2 };
                var id = await svc.GetCurrentUserIdAsync(new ClaimsPrincipal(new ClaimsIdentity()), ctx);
                Assert.Equal(sharedGuestId, id);
            }));

        using var verifyDb = new ApplicationDbContext(_options);
        Assert.Equal(1, await verifyDb.Users.CountAsync(u => u.Id == sharedGuestId));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { /* ignore temp cleanup errors */ }
        }
    }
}
