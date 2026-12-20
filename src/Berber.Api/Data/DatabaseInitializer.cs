using Berber.Api.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Data;

/// <summary>
/// Runs once at startup: applies pending migrations, makes sure the roles exist and creates the
/// first owner account from configuration (Seed:OwnerEmail / Seed:OwnerPassword) if there is none.
/// The app ships as a single container, so migrating on startup keeps deployment to one step.
/// </summary>
public static class DatabaseInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        await using var scope = services.CreateAsyncScope();
        var sp = scope.ServiceProvider;

        if (config.GetValue("Database:MigrateOnStartup", true))
        {
            await sp.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        }

        var roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles.All)
        {
            if (!await roles.RoleExistsAsync(role))
            {
                await roles.CreateAsync(new IdentityRole(role));
            }
        }

        var email = config["Seed:OwnerEmail"];
        var password = config["Seed:OwnerPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        var users = sp.GetRequiredService<UserManager<AppUser>>();
        if ((await users.GetUsersInRoleAsync(Roles.Owner)).Count > 0)
        {
            return;
        }

        var owner = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        var created = await users.CreateAsync(owner, password);
        if (!created.Succeeded)
        {
            throw new InvalidOperationException(
                "Could not create the owner account: " + string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        await users.AddToRoleAsync(owner, Roles.Owner);
        logger.LogInformation("Created owner account {Email}", email);
    }
}
