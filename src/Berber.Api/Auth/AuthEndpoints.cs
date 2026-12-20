using System.Security.Claims;
using Berber.Api.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Auth;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth").AddEndpointFilter<AntiforgeryFilter>();

        // The SPA calls this on load and after login/logout: it sets the anti-forgery cookie and
        // returns the matching token to send back in the X-XSRF-TOKEN header.
        auth.MapGet("/csrf", (HttpContext http, IAntiforgery antiforgery) =>
            TypedResults.Ok(new CsrfResponse(antiforgery.GetAndStoreTokens(http).RequestToken!)));

        auth.MapPost("/login", async Task<Results<Ok<MeResponse>, ProblemHttpResult>> (
            LoginRequest request, SignInManager<AppUser> signIn, UserManager<AppUser> users, AppDbContext db) =>
        {
            var result = await signIn.PasswordSignInAsync(
                request.Email?.Trim() ?? "", request.Password ?? "", isPersistent: true, lockoutOnFailure: true);

            if (result.IsLockedOut)
            {
                return Problem(StatusCodes.Status401Unauthorized, "locked_out",
                    "Çok fazla hatalı deneme yapıldı. Lütfen birkaç dakika sonra tekrar deneyin.");
            }

            if (!result.Succeeded)
            {
                return Problem(StatusCodes.Status401Unauthorized, "invalid_credentials", "E-posta veya şifre hatalı.");
            }

            var user = await users.FindByEmailAsync(request.Email!.Trim());
            return TypedResults.Ok(await DescribeAsync(user!, users, db));
        });

        auth.MapPost("/logout", async (SignInManager<AppUser> signIn) =>
        {
            await signIn.SignOutAsync();
            return TypedResults.NoContent();
        }).RequireAuthorization();

        auth.MapGet("/me", async Task<Results<Ok<MeResponse>, UnauthorizedHttpResult>> (
            ClaimsPrincipal principal, UserManager<AppUser> users, AppDbContext db) =>
        {
            var user = await users.GetUserAsync(principal);
            return user is null ? TypedResults.Unauthorized() : TypedResults.Ok(await DescribeAsync(user, users, db));
        }).RequireAuthorization();

        auth.MapGet("/invites/{token}", async Task<Results<Ok<InviteInfoResponse>, NotFound>> (
            string token, InviteService invites, CancellationToken ct) =>
            await invites.FindUsableAsync(token, ct) is { } invite
                ? TypedResults.Ok(new InviteInfoResponse(invite.Email, invite.ExpiresUtc))
                : TypedResults.NotFound());

        auth.MapPost("/accept-invite", async Task<Results<Ok<MeResponse>, ValidationProblem, ProblemHttpResult>> (
            AcceptInviteRequest request, InviteService invites, SignInManager<AppUser> signIn,
            UserManager<AppUser> users, AppDbContext db, CancellationToken ct) =>
        {
            switch (await invites.AcceptAsync(request, ct))
            {
                case InviteOutcome.Accepted accepted:
                    await signIn.SignInAsync(accepted.User, isPersistent: true);
                    return TypedResults.Ok(await DescribeAsync(accepted.User, users, db));
                case InviteOutcome.Invalid invalid:
                    return TypedResults.ValidationProblem(invalid.Errors);
                default:
                    return Problem(StatusCodes.Status400BadRequest, "invite_invalid",
                        "Davet bağlantısı geçersiz, süresi dolmuş ya da daha önce kullanılmış.");
            }
        });

        var panel = app.MapGroup("/api/panel").WithTags("Panel")
            .RequireAuthorization(Policies.Staff)
            .AddEndpointFilter<AntiforgeryFilter>();

        panel.MapPost("/invites", async Task<Results<Created<InviteCreatedResponse>, ValidationProblem, ProblemHttpResult>> (
            CreateInviteRequest request, InviteService invites, CancellationToken ct) =>
            await invites.CreateAsync(request.Email, ct) switch
            {
                InviteOutcome.Created c => TypedResults.Created((string?)null, new InviteCreatedResponse(c.Url, c.ExpiresUtc)),
                InviteOutcome.Invalid i => TypedResults.ValidationProblem(i.Errors),
                _ => Problem(StatusCodes.Status409Conflict, "email_in_use", "Bu e-posta adresiyle zaten bir hesap var."),
            }).RequireAuthorization(Policies.Owner);

        return app;
    }

    private static async Task<MeResponse> DescribeAsync(AppUser user, UserManager<AppUser> users, AppDbContext db)
    {
        var roles = await users.GetRolesAsync(user);
        var role = roles.Contains(Roles.Owner) ? Roles.Owner : Roles.Barber;
        var barberId = await db.Barbers.Where(b => b.UserId == user.Id).Select(b => (Guid?)b.Id).SingleOrDefaultAsync();
        return new MeResponse(user.Email!, role, barberId);
    }

    private static ProblemHttpResult Problem(int status, string code, string title) =>
        TypedResults.Problem(statusCode: status, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
