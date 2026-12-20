using System.Security.Claims;
using Berber.Api.Auth;
using Berber.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Panel;

/// <summary>Who is calling the panel: the owner sees everything, a barber only their own calendar.</summary>
public sealed record StaffMember(bool IsOwner, Guid? BarberId)
{
    /// <summary>May this person see or change the calendar of the given barber?</summary>
    public bool CanAccess(Guid barberId) => IsOwner || BarberId == barberId;
}

public sealed class CurrentStaff(AppDbContext db)
{
    public async Task<StaffMember> GetAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.IsInRole(Roles.Owner))
        {
            return new StaffMember(IsOwner: true, BarberId: null);
        }

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var barberId = await db.Barbers.AsNoTracking()
            .Where(b => b.UserId == userId)
            .Select(b => (Guid?)b.Id)
            .SingleOrDefaultAsync(ct);
        return new StaffMember(IsOwner: false, barberId);
    }
}
