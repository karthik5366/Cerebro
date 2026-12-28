using System.Security.Claims;
using Cerebro.Data;
using Cerebro.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Cerebro.Services;

public interface ICurrentUserService
{
    Task<string> GetCurrentUserIdAsync(ClaimsPrincipal principal, HttpContext httpContext, bool createGuestIfMissing = true);
    bool IsAdmin(ClaimsPrincipal principal);
}

public sealed class CurrentUserService : ICurrentUserService
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public CurrentUserService(ApplicationDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public bool IsAdmin(ClaimsPrincipal principal) => principal.IsInRole("Admin");

    public async Task<string> GetCurrentUserIdAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        bool createGuestIfMissing = true)
    {
        if (principal.Identity?.IsAuthenticated == true)
        {
            var loggedInUserId = _userManager.GetUserId(principal);
            if (!string.IsNullOrEmpty(loggedInUserId))
                return loggedInUserId;
        }

        // Session-isolated guest ID
        var guestId = httpContext.Session.GetString("GuestSessionId");
        if (string.IsNullOrEmpty(guestId))
        {
            if (!createGuestIfMissing)
                return string.Empty;

            guestId = $"guest_{Guid.NewGuid():N}";
            httpContext.Session.SetString("GuestSessionId", guestId);
        }

        if (!createGuestIfMissing)
            return guestId;

        // Guarantee normalized guest record exists in AspNetUsers for FK integrity
        if (!await _db.Users.AsNoTracking().AnyAsync(u => u.Id == guestId))
        {
            var guest = new ApplicationUser
            {
                Id = guestId,
                UserName = $"{guestId}@guest.local",
                NormalizedUserName = $"{guestId.ToUpperInvariant()}@GUEST.LOCAL",
                Email = $"{guestId}@guest.local",
                NormalizedEmail = $"{guestId.ToUpperInvariant()}@GUEST.LOCAL",
                EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString(),
                CreatedAtUtc = DateTime.UtcNow
            };

            _db.Users.Add(guest);
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Concurrent request from the same session already inserted this guest row
                _db.Entry(guest).State = EntityState.Detached;
                if (!await _db.Users.AsNoTracking().AnyAsync(u => u.Id == guestId))
                    throw;
            }
        }

        return guestId;
    }
}
