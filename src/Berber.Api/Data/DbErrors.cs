using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Berber.Api.Data;

public static class DbErrors
{
    /// <summary>The no_overlap constraint refused the row: the slot is already taken.</summary>
    public static bool IsOverlap(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation };
}
