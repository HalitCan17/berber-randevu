using System.Security.Claims;
using Berber.Api.Auth;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Berber.Api.Panel;

public static class PanelEndpoints
{
    public static IEndpointRouteBuilder MapPanelEndpoints(this IEndpointRouteBuilder app)
    {
        var panel = app.MapGroup("/api/panel").WithTags("Panel")
            .RequireAuthorization(Policies.Staff)
            .AddEndpointFilter<AntiforgeryFilter>();

        panel.MapGet("/barbers", async (ClaimsPrincipal user, CurrentStaff current, PanelAppointmentService panelService,
            CancellationToken ct) => TypedResults.Ok(await panelService.ListBarbersAsync(await current.GetAsync(user, ct), ct)));

        panel.MapGet("/appointments", async Task<Results<Ok<List<PanelAppointmentResponse>>, ValidationProblem, ForbidHttpResult>> (
            DateTimeOffset from, DateTimeOffset to, Guid? barberId,
            ClaimsPrincipal user, CurrentStaff current, PanelAppointmentService panelService, CancellationToken ct) =>
        {
            if (to <= from || to - from > TimeSpan.FromDays(PanelAppointmentService.MaxRangeDays))
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["to"] = [$"Bitiş başlangıçtan sonra olmalı ve aralık en fazla {PanelAppointmentService.MaxRangeDays} gün olabilir."],
                });
            }

            var staff = await current.GetAsync(user, ct);
            if (barberId is { } wanted && !staff.CanAccess(wanted))
            {
                return TypedResults.Forbid();
            }

            // A barber always gets their own calendar; the owner gets everyone unless they filter.
            var filter = staff.IsOwner ? barberId : staff.BarberId ?? Guid.Empty;
            return TypedResults.Ok(await panelService.ListAsync(from, to, filter, ct));
        });

        panel.MapPatch("/appointments/{id:guid}/status", async (
            Guid id, StatusChangeRequest request,
            ClaimsPrincipal user, CurrentStaff current, PanelAppointmentService panelService, CancellationToken ct) =>
            ToResult(await panelService.ChangeStatusAsync(await current.GetAsync(user, ct), id, request.Status, ct), created: false));

        panel.MapPost("/appointments", async (
            ManualBookingRequest request,
            ClaimsPrincipal user, CurrentStaff current, PanelAppointmentService panelService, CancellationToken ct) =>
            ToResult(await panelService.CreateManualAsync(await current.GetAsync(user, ct), request, ct), created: true));

        return app;
    }

    private static IResult ToResult(PanelOutcome outcome, bool created) => outcome switch
    {
        PanelOutcome.Ok ok when created => TypedResults.Created($"/api/panel/appointments/{ok.Appointment.Id}", ok.Appointment),
        PanelOutcome.Ok ok => TypedResults.Ok(ok.Appointment),
        PanelOutcome.NotFound => TypedResults.NotFound(),
        PanelOutcome.Forbidden => TypedResults.Forbid(),
        PanelOutcome.Invalid invalid => TypedResults.ValidationProblem(invalid.Errors),
        PanelOutcome.Conflict conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict,
            title: conflict.Title, extensions: new Dictionary<string, object?> { ["code"] = conflict.Code }),
        _ => throw new InvalidOperationException($"Unhandled outcome {outcome}"),
    };
}
