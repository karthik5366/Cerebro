using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Cerebro.Pages.Account;

public class AccessDeniedModel : PageModel
{
    private readonly ILogger<AccessDeniedModel> _logger;

    public AccessDeniedModel(ILogger<AccessDeniedModel> logger)
    {
        _logger = logger;
    }

    public void OnGet()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        _logger.LogWarning(
            "Access denied for user {User} on path {Path}",
            User.Identity?.Name ?? "anonymous",
            HttpContext.Request.Query["ReturnUrl"].ToString());
    }
}
