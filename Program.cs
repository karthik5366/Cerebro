using Cerebro.Data;
using Cerebro.Middleware;
using Cerebro.Models;
using Cerebro.Options;
using Cerebro.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// WebApplication.CreateBuilder already loads User Secrets in Development with proper precedence
// (appsettings -> user-secrets -> env vars -> command line).

// 1. Options with DataAnnotations + startup validation
builder.Services.AddOptions<AiServiceOptions>()
    .Bind(builder.Configuration.GetSection(AiServiceOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// 2. Database Configuration (SqlServer default | Sqlite for CI / Linux / macOS demos)
var dbProvider = builder.Configuration["Database:Provider"] ?? "SqlServer";
builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    if (string.Equals(dbProvider, "Sqlite", StringComparison.OrdinalIgnoreCase))
    {
        var sqliteConn = builder.Configuration.GetConnectionString("SqliteConnection") ?? "Data Source=cerebro.db";
        options.UseSqlite(sqliteConn);
    }
    else
    {
        var sqlServerConn = builder.Configuration.GetConnectionString("DefaultConnection")
            ?? "Server=(localdb)\\mssqllocaldb;Database=CerebroDb_v2;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True";
        options.UseSqlServer(sqlServerConn);
    }
});

// 3. Identity with Role Management, Lockout & Hardened Password Policy
builder.Services.AddDefaultIdentity<ApplicationUser>(options =>
{
    options.SignIn.RequireConfirmedAccount = false;
    options.Password.RequireDigit = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;

    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
})
.AddRoles<IdentityRole>()
.AddEntityFrameworkStores<ApplicationDbContext>();

// 4. Hardened Cookie Configuration
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

// 5. Session Engine
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(60);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

// 6. Health Checks, Domain, AI, User & Infrastructure Services
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

builder.Services.AddMemoryCache();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<IDocumentAccessService, DocumentAccessService>();
builder.Services.AddSingleton<IQuizRateLimitService>(sp =>
{
    var aiOpts = sp.GetRequiredService<IOptions<AiServiceOptions>>().Value;
    return new QuizRateLimitService(TimeSpan.FromSeconds(aiOpts.QuizCooldownSeconds));
});
builder.Services.AddHttpClient<IAiQuizService, AiQuizService>();
builder.Services.AddScoped<IDocumentParserService, DocumentParserService>();
builder.Services.AddScoped<IGradingService, GradingService>();
builder.Services.AddHostedService<GuestCleanupService>();
builder.Services.AddRazorPages();

var app = builder.Build();

// 7. Apply Migrations (SqlServer) / EnsureCreated (Sqlite demo) + Seed Admin
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    if (db.Database.IsSqlite())
        await db.Database.EnsureCreatedAsync();
    else
        await db.Database.MigrateAsync();

    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");

    if (!await roleManager.RoleExistsAsync("Admin"))
    {
        var roleResult = await roleManager.CreateAsync(new IdentityRole("Admin"));
        if (!roleResult.Succeeded)
            throw new InvalidOperationException($"Failed to create Admin role: {string.Join("; ", roleResult.Errors.Select(e => e.Description))}");
    }

    var adminEmail = builder.Configuration["AdminSeed:Email"] ?? "admin@cerebro.local";
    var adminPassword = builder.Configuration["AdminSeed:Password"]
        ?? (app.Environment.IsDevelopment()
            ? "Admin@123"
            : throw new InvalidOperationException(
                "AdminSeed:Password not configured. Set it via environment variable AdminSeed__Password or user-secrets."));

    var adminUser = await userManager.FindByEmailAsync(adminEmail);
    if (adminUser == null)
    {
        adminUser = new ApplicationUser { UserName = adminEmail, Email = adminEmail, EmailConfirmed = true };
        var createResult = await userManager.CreateAsync(adminUser, adminPassword);
        if (!createResult.Succeeded)
            throw new InvalidOperationException($"Failed to seed Admin user: {string.Join("; ", createResult.Errors.Select(e => e.Description))}");
        logger.LogInformation("Seeded administrator account {Email}", adminEmail);
    }

    if (!await userManager.IsInRoleAsync(adminUser, "Admin"))
    {
        var roleAssign = await userManager.AddToRoleAsync(adminUser, "Admin");
        if (!roleAssign.Succeeded)
            throw new InvalidOperationException($"Failed to assign Admin role: {string.Join("; ", roleAssign.Errors.Select(e => e.Description))}");
    }
}

// 8. Middleware Pipeline
app.UseExceptionHandler("/Error");
app.UseMiddleware<SecurityHeadersMiddleware>();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseSession();

app.MapHealthChecks("/health");
app.MapRazorPages();
app.Run();

public partial class Program { }
