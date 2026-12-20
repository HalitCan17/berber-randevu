using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Berber.Api.Auth;
using Berber.Api.Booking;
using Berber.Api.Common;
using Berber.Api.Data;
using Berber.Api.Jobs;
using Berber.Api.Manage;
using Berber.Api.Notifications;
using Berber.Api.Panel;
using Berber.Api.Scheduling;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");

// The factory also registers AppDbContext as a scoped service for endpoints.
builder.Services.AddDbContextFactory<AppDbContext>(options => options
    .UseNpgsql(connectionString)
    .UseSnakeCaseNamingConvention());

// Encryption keys for cookies and stored tokens live in the database, so restarts don't invalidate them.
builder.Services.AddDataProtection()
    .SetApplicationName("BerberRandevu")
    .PersistKeysToDbContext<AppDbContext>();

// ---- Auth: ASP.NET Core Identity with an HttpOnly cookie (the SPA is served from the same origin) ----
builder.Services.AddIdentityCore<AppUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 8;
        o.Password.RequireDigit = true;
        o.Password.RequireLowercase = true;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "berber.auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
    o.SlidingExpiration = true;
    // This is an API: answer 401/403 instead of redirecting to a login page.
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
});

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Owner, p => p.RequireRole(Roles.Owner))
    .AddPolicy(Policies.Staff, p => p.RequireRole(Roles.Owner, Roles.Barber));

builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = AntiforgeryFilter.HeaderName;
    o.Cookie.Name = "berber.csrf";
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

// ---- Application services ----
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<AppOptions>(builder.Configuration.GetSection(AppOptions.Section));
builder.Services.AddSingleton<ManageLinks>();
builder.Services.AddScoped<ScheduleRepository>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<ManageService>();
builder.Services.AddScoped<InviteService>();
builder.Services.AddScoped<CurrentStaff>();
builder.Services.AddScoped<PanelAppointmentService>();
builder.Services.AddScoped<ScheduleChangeRunner>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<StatsService>();
builder.Services.AddScoped<CustomerDataService>();

// ---- Notifications and background jobs ----
var notifications = builder.Configuration.GetSection(NotificationOptions.Section).Get<NotificationOptions>() ?? new();
builder.Services.Configure<NotificationOptions>(builder.Configuration.GetSection(NotificationOptions.Section));
if (notifications.SendsRealEmail)
{
    if (string.IsNullOrWhiteSpace(notifications.Smtp.Host) || string.IsNullOrWhiteSpace(notifications.Smtp.FromAddress))
    {
        throw new InvalidOperationException("Notifications:EmailMode is Smtp but Notifications:Smtp:Host/FromAddress are not set.");
    }

    builder.Services.AddSingleton<INotificationChannel, SmtpEmailChannel>();
}
else
{
    builder.Services.AddSingleton<INotificationChannel>(sp =>
        new CapturingChannel(BookingMessages.Email, sp.GetRequiredService<ILogger<CapturingChannel>>()));
}

// No SMS provider yet: messages are captured (logged and listed in the panel) until one is plugged in.
builder.Services.AddSingleton<INotificationChannel>(sp =>
    new CapturingChannel(BookingMessages.Sms, sp.GetRequiredService<ILogger<CapturingChannel>>()));

var jobsEnabled = builder.Configuration.GetValue("Jobs:Enabled", true);
builder.Services.AddBackgroundJob<OutboxDispatchJob>(TimeSpan.FromSeconds(notifications.DispatchIntervalSeconds), jobsEnabled);
builder.Services.AddBackgroundJob<ReminderJob>(TimeSpan.FromMinutes(1), jobsEnabled);
builder.Services.AddBackgroundJob<RetentionJob>(TimeSpan.FromHours(6), jobsEnabled);

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();

var bookingsPerMinute = builder.Configuration.GetValue("RateLimiting:BookingPerMinute", 10);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(BookingEndpoints.RateLimitPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = bookingsPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

await DatabaseInitializer.InitializeAsync(app.Services, app.Configuration, app.Logger);

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthEndpoints();
app.MapBookingEndpoints();
app.MapManageEndpoints();
app.MapAuthEndpoints();
app.MapPanelEndpoints();
app.MapSettingsEndpoints();
app.MapMessageLogEndpoints();

app.Run();
