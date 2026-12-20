using System.Net.Mail;
using Berber.Api.Common;
using Berber.Api.Data;
using Berber.Api.Domain;
using Berber.Api.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Berber.Api.Auth;

public abstract record InviteOutcome
{
    public sealed record Created(string Url, DateTimeOffset ExpiresUtc) : InviteOutcome;
    public sealed record Accepted(AppUser User) : InviteOutcome;
    public sealed record Invalid(Dictionary<string, string[]> Errors) : InviteOutcome;
    public sealed record EmailInUse : InviteOutcome;
    public sealed record InviteNotUsable : InviteOutcome;
}

/// <summary>The owner adds barbers by sending them a single-use, expiring link.</summary>
public sealed class InviteService(
    AppDbContext db, UserManager<AppUser> users, TimeProvider clock, IOptions<AppOptions> app)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    public async Task<InviteOutcome> CreateAsync(string? emailInput, CancellationToken ct)
    {
        var email = emailInput?.Trim() ?? "";
        if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || !parsed.Host.Contains('.'))
        {
            return new InviteOutcome.Invalid(new() { ["email"] = ["Geçerli bir e-posta adresi girin."] });
        }

        if (await users.FindByEmailAsync(email) is not null)
        {
            return new InviteOutcome.EmailInUse();
        }

        var now = clock.GetUtcNow();
        var (token, hash) = TokenService.Create();
        var invite = new Invite { Id = Guid.NewGuid(), TokenHash = hash, Email = email, ExpiresUtc = now + Lifetime };
        var url = app.Value.InviteUrl(token);
        var shopName = await db.ShopSettings.Select(s => s.Name).SingleAsync(ct);

        db.Invites.Add(invite);
        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            Channel = BookingMessages.Email,
            To = email,
            Subject = $"{shopName} randevu paneline davet edildiniz",
            Body = $"""
                Merhaba,

                {shopName} sizi randevu paneline berber olarak davet etti.
                Hesabınızı oluşturmak için aşağıdaki bağlantıya tıklayın (7 gün geçerlidir):

                {url}
                """,
            Kind = NotificationKind.BarberInvite,
            DueUtc = now,
        });
        await db.SaveChangesAsync(ct);

        return new InviteOutcome.Created(url, invite.ExpiresUtc);
    }

    /// <summary>The invite behind a token, if it is still unused and not expired.</summary>
    public Task<Invite?> FindUsableAsync(string token, CancellationToken ct)
    {
        var hash = TokenService.Hash(token);
        var now = clock.GetUtcNow();
        return db.Invites.AsNoTracking()
            .SingleOrDefaultAsync(i => i.TokenHash == hash && i.UsedUtc == null && i.ExpiresUtc > now, ct);
    }

    public async Task<InviteOutcome> AcceptAsync(AcceptInviteRequest request, CancellationToken ct)
    {
        var displayName = request.DisplayName?.Trim() ?? "";
        if (displayName.Length is < 2 or > 80)
        {
            return new InviteOutcome.Invalid(new() { ["displayName"] = ["Görünen ad 2-80 karakter olmalı."] });
        }

        if (string.IsNullOrEmpty(request.Token) || await FindUsableAsync(request.Token, ct) is not { } invite)
        {
            return new InviteOutcome.InviteNotUsable();
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Claim the invite atomically: of two simultaneous accepts only one can flip UsedUtc from null.
        var now = clock.GetUtcNow();
        var claimed = await db.Invites
            .Where(i => i.Id == invite.Id && i.UsedUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedUtc, now), ct);
        if (claimed == 0)
        {
            return new InviteOutcome.InviteNotUsable();
        }

        var user = new AppUser { UserName = invite.Email, Email = invite.Email, EmailConfirmed = true };
        var created = await users.CreateAsync(user, request.Password ?? "");
        if (!created.Succeeded)
        {
            // Rolling back also un-claims the invite, so the barber can retry with a better password.
            await tx.RollbackAsync(ct);
            return new InviteOutcome.Invalid(new()
            {
                [created.Errors.Any(e => e.Code.StartsWith("Password")) ? "password" : "email"] =
                    created.Errors.Select(e => e.Description).ToArray(),
            });
        }

        await users.AddToRoleAsync(user, Roles.Barber);
        db.Barbers.Add(new Barber { Id = Guid.NewGuid(), DisplayName = displayName, IsActive = true, UserId = user.Id });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new InviteOutcome.Accepted(user);
    }
}
