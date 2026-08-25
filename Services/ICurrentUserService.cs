using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Cerebro.Data;
using Cerebro.Models;

namespace Cerebro.Services;

public interface ICurrentUserService
{
    Task<string> GetCurrentUserIdAsync(ClaimsPrincipal principal, HttpContext httpContext);
    bool IsAdmin(ClaimsPrincipal principal);
}

public class CurrentUserService : ICurrentUserService
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public CurrentUserService(ApplicationDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public bool IsAdmin(ClaimsPrincipal principal) => principal.IsInRole("Admin");

    public async Task<string> GetCurrentUserIdAsync(ClaimsPrincipal principal, HttpContext httpContext)
    {
        if (principal.Identity?.IsAuthenticated == true)
        {
            var loggedInUserId = _userManager.GetUserId(principal);
            if (!string.IsNullOrEmpty(loggedInUserId)) return loggedInUserId;
        }

        // Session-isolated guest ID
        var guestId = httpContext.Session.GetString("GuestSessionId");
        if (string.IsNullOrEmpty(guestId))
        {
            guestId = $"guest_{Guid.NewGuid():N}";
            httpContext.Session.SetString("GuestSessionId", guestId);
        }

        // Guarantee normalized guest record exists in AspNetUsers for FK integrity
        if (!await _db.Users.AnyAsync(u => u.Id == guestId))
        {
            _db.Users.Add(new ApplicationUser
            {
                Id = guestId,
                UserName = $"{guestId}@guest.local",
                NormalizedUserName = $"{guestId.ToUpperInvariant()}@GUEST.LOCAL",
                Email = $"{guestId}@guest.local",
                NormalizedEmail = $"{guestId.ToUpperInvariant()}@GUEST.LOCAL",
                EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString()
            });
            await _db.SaveChangesAsync();
        }

        return guestId;
    }
}