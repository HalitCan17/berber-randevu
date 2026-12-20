using Berber.Api.Auth;
using Berber.Api.Data;
using Berber.Api.Domain;
using Berber.Api.Jobs;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Panel;

public enum MessageStatus { Pending, Sent, Failed }

public sealed record MessageLogResponse(
    Guid Id, string Channel, string To, string? Subject, string Body, NotificationKind Kind, Guid? AppointmentId,
    MessageStatus Status, DateTimeOffset DueUtc, DateTimeOffset? SentUtc, int Attempts, string? LastError);

/// <summary>The owner's view of what went out (or failed to): useful for support and in demo mode.</summary>
public static class MessageLogEndpoints
{
    public const int MaxRows = 200;

    public static IEndpointRouteBuilder MapMessageLogEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/panel/messages", async (MessageStatus? status, AppDbContext db, CancellationToken ct) =>
        {
            var query = db.OutboxMessages.AsNoTracking();
            query = status switch
            {
                MessageStatus.Sent => query.Where(m => m.SentUtc != null),
                MessageStatus.Failed => query.Where(m => m.SentUtc == null && m.Attempts >= OutboxDispatchJob.MaxAttempts),
                MessageStatus.Pending => query.Where(m => m.SentUtc == null && m.Attempts < OutboxDispatchJob.MaxAttempts),
                _ => query,
            };

            var rows = await query
                .OrderByDescending(m => m.SentUtc ?? m.DueUtc)
                .Take(MaxRows)
                .ToListAsync(ct);

            return TypedResults.Ok(rows.Select(m => new MessageLogResponse(
                m.Id, m.Channel, m.To, m.Subject, m.Body, m.Kind, m.AppointmentId,
                m.SentUtc is not null ? MessageStatus.Sent
                    : m.Attempts >= OutboxDispatchJob.MaxAttempts ? MessageStatus.Failed
                    : MessageStatus.Pending,
                m.DueUtc, m.SentUtc, m.Attempts, m.LastError)).ToList());
        })
        .WithTags("Panel")
        .RequireAuthorization(Policies.Owner);

        return app;
    }
}
