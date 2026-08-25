using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Cerebro.Data;
using Cerebro.Models;
using Cerebro.Services;

var builder = WebApplication.CreateBuilder(args);

// Load User Secrets in Development AND Production
builder.Configuration.AddUserSecrets<Program>(optional: true);

// 1. Database Configuration
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Server=(localdb)\\mssqllocaldb;Database=CerebroDb_v2;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"));

// 2. Identity with Role Management
builder.Services.AddDefaultIdentity<ApplicationUser>(options =>
{
    options.SignIn.RequireConfirmedAccount = false;
    options.Password.RequireDigit = false;
    options.Password.RequiredLength = 6;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = false;
})
.AddRoles<IdentityRole>()
.AddEntityFrameworkStores<ApplicationDbContext>();

// 3. Security Redirect Paths
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
});

// 4. Session Engine
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(60);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

// 5. Domain, AI, User & Infrastructure Services
builder.Services.AddMemoryCache();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<IDocumentAccessService, DocumentAccessService>();
builder.Services.AddScoped<IQuizRateLimitService, QuizRateLimitService>();
builder.Services.AddHttpClient<IAiQuizService, AiQuizService>();
builder.Services.AddScoped<IDocumentParserService, DocumentParserService>();
builder.Services.AddScoped<IGradingService, GradingService>();
builder.Services.AddRazorPages();

var app = builder.Build();

// 6. Apply Migrations + Seed Admin + Guest Cleanup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await db.Database.MigrateAsync(); // was EnsureCreated()

    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    if (!await roleManager.RoleExistsAsync("Admin"))
        await roleManager.CreateAsync(new IdentityRole("Admin"));

    // #16: Admin credentials from configuration — no hardcoded production password
    var adminEmail = builder.Configuration["AdminSeed:Email"] ?? "admin@cerebro.local";
    var adminPassword = builder.Configuration["AdminSeed:Password"]
        ?? (app.Environment.IsDevelopment()
            ? "Admin@123" // dev-only fallback
            : throw new InvalidOperationException(
                "AdminSeed:Password not configured. Run: dotnet user-secrets set \"AdminSeed:Password\" \"<password>\""));

    var adminUser = await userManager.FindByEmailAsync(adminEmail);
    if (adminUser == null)
    {
        adminUser = new ApplicationUser { UserName = adminEmail, Email = adminEmail, EmailConfirmed = true };
        await userManager.CreateAsync(adminUser, adminPassword);
    }

    if (!await userManager.IsInRoleAsync(adminUser, "Admin"))
        await userManager.AddToRoleAsync(adminUser, "Admin");

    // #13: Cleanup guest accounts older than 7 days (FK-safe order)
    await CleanupStaleGuestsAsync(db);
}

// #21: Global exception handler — always on, logs via ErrorModel
app.UseExceptionHandler("/Error");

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
app.MapRazorPages();
app.Run();

static async Task CleanupStaleGuestsAsync(ApplicationDbContext db)
{
    var cutoff = DateTime.UtcNow.AddDays(-7);
    var staleGuests = await db.Users
        .Where(u => u.Id.StartsWith("guest_") && u.CreatedAtUtc < cutoff)
        .ToListAsync();

    if (staleGuests.Count == 0) return;

    var ids = staleGuests.Select(g => g.Id).ToList();

    db.QuizAttempts.RemoveRange(await db.QuizAttempts.Where(a => ids.Contains(a.StudentId)).ToListAsync());
    db.Quizzes.RemoveRange(await db.Quizzes.Where(q => ids.Contains(q.CreatedByUserId)).ToListAsync()); // Questions cascade
    db.StudyDocuments.RemoveRange(await db.StudyDocuments.Where(d => ids.Contains(d.UserId)).ToListAsync());
    db.TokenLogs.RemoveRange(await db.TokenLogs.Where(t => ids.Contains(t.UserId)).ToListAsync());
    db.Users.RemoveRange(staleGuests);

    await db.SaveChangesAsync();
}