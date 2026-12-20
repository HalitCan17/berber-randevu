using System.Security.Claims;
using Berber.Api.Auth;
using Berber.Api.Common;

namespace Berber.Api.Panel;

public static class SettingsEndpoints
{
    public static IEndpointRouteBuilder MapSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var panel = app.MapGroup("/api/panel").WithTags("Panel settings")
            .RequireAuthorization(Policies.Staff)
            .AddEndpointFilter<AntiforgeryFilter>();

        // ---- services (everyone reads, owner writes) ----

        panel.MapGet("/services", async (SettingsService settings, CancellationToken ct) =>
            TypedResults.Ok(await settings.ListServicesAsync(ct)));

        panel.MapPost("/services", async (ServiceRequest request, SettingsService settings, CancellationToken ct) =>
            await settings.SaveServiceAsync(null, request, ct) switch
            {
                ({ } s, _) => TypedResults.Created($"/api/panel/services/{s.Id}", s),
                (_, var errors) => (IResult)TypedResults.ValidationProblem(errors),
            }).RequireAuthorization(Policies.Owner);

        panel.MapPut("/services/{id:guid}", async (Guid id, ServiceRequest request, SettingsService settings, CancellationToken ct) =>
            await settings.SaveServiceAsync(id, request, ct) switch
            {
                ({ } s, _) => TypedResults.Ok(s),
                (_, { Count: > 0 } errors) => TypedResults.ValidationProblem(errors),
                _ => (IResult)TypedResults.NotFound(),
            }).RequireAuthorization(Policies.Owner);

        // ---- shop ----

        panel.MapGet("/settings/shop", async (SettingsService settings, CancellationToken ct) =>
            TypedResults.Ok(await settings.GetShopAsync(ct)));

        panel.MapPut("/settings/shop", async (ShopSettingsDto request, SettingsService settings, CancellationToken ct) =>
            await settings.UpdateShopAsync(request, ct) is { Count: > 0 } errors
                ? (IResult)TypedResults.ValidationProblem(errors)
                : TypedResults.Ok(await settings.GetShopAsync(ct)))
            .RequireAuthorization(Policies.Owner);

        // ---- barbers ----

        panel.MapGet("/barbers/{id:guid}", async (Guid id, ClaimsPrincipal user, CurrentStaff current,
            SettingsService settings, CancellationToken ct) =>
            await settings.GetBarberAsync(await current.GetAsync(user, ct), id, ct) switch
            {
                (_, true) => TypedResults.Forbid(),
                ({ } barber, _) => TypedResults.Ok(barber),
                _ => (IResult)TypedResults.NotFound(),
            });

        panel.MapPut("/barbers/{id:guid}", async (Guid id, BarberUpdateRequest request, bool? cancelConflicts,
            SettingsService settings, CancellationToken ct) =>
            ToResult(await settings.UpdateBarberAsync(id, request, cancelConflicts == true, ct)))
            .RequireAuthorization(Policies.Owner);

        panel.MapPut("/barbers/{id:guid}/schedule", async (Guid id, ScheduleRequest request, bool? cancelConflicts,
            ClaimsPrincipal user, CurrentStaff current, SettingsService settings, CancellationToken ct) =>
            ToResult(await settings.SetScheduleAsync(await current.GetAsync(user, ct), id, request, cancelConflicts == true, ct)));

        panel.MapPost("/barbers/{id:guid}/time-offs", async (Guid id, TimeOffRequest request, bool? cancelConflicts,
            ClaimsPrincipal user, CurrentStaff current, SettingsService settings, CancellationToken ct) =>
            ToResult(await settings.AddTimeOffAsync(await current.GetAsync(user, ct), id, request, cancelConflicts == true, ct),
                created: true));

        panel.MapDelete("/time-offs/{id:guid}", async (Guid id, ClaimsPrincipal user, CurrentStaff current,
            SettingsService settings, CancellationToken ct) =>
            await settings.DeleteTimeOffAsync(await current.GetAsync(user, ct), id, ct) switch
            {
                true => TypedResults.NoContent(),
                false => TypedResults.NotFound(),
                null => (IResult)TypedResults.Forbid(),
            });

        // ---- holidays ----

        panel.MapGet("/holidays", async (SettingsService settings, CancellationToken ct) =>
            TypedResults.Ok(await settings.ListHolidaysAsync(ct)));

        panel.MapPut("/holidays/{date}", async (DateOnly date, HolidayRequest request, bool? cancelConflicts,
            SettingsService settings, CancellationToken ct) =>
            ToResult(await settings.SetHolidayAsync(date, request, cancelConflicts == true, ct)))
            .RequireAuthorization(Policies.Owner);

        panel.MapDelete("/holidays/{date}", async (DateOnly date, SettingsService settings, CancellationToken ct) =>
            await settings.DeleteHolidayAsync(date, ct) ? (IResult)TypedResults.NoContent() : TypedResults.NotFound())
            .RequireAuthorization(Policies.Owner);

        // ---- statistics ----

        panel.MapGet("/stats", async (DateTimeOffset from, DateTimeOffset to, Guid? barberId,
            ClaimsPrincipal user, CurrentStaff current, StatsService stats, CancellationToken ct) =>
        {
            if (to <= from || to - from > TimeSpan.FromDays(StatsService.MaxRangeDays))
            {
                return (IResult)TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["to"] = [$"Bitiş başlangıçtan sonra olmalı ve aralık en fazla {StatsService.MaxRangeDays} gün olabilir."],
                });
            }

            var staff = await current.GetAsync(user, ct);
            if (barberId is { } wanted && !staff.CanAccess(wanted))
            {
                return TypedResults.Forbid();
            }

            var filter = staff.IsOwner ? barberId : staff.BarberId ?? Guid.Empty;
            return TypedResults.Ok(await stats.GetAsync(from, to, filter, ct));
        });

        // ---- KVKK ----

        panel.MapPost("/customers/anonymize", async (AnonymizeRequest request, CustomerDataService customers, CancellationToken ct) =>
            PhoneNumber.TryNormalize(request.Phone, out var phone)
                ? (IResult)TypedResults.Ok(await customers.AnonymizeByPhoneAsync(phone, ct))
                : TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["phone"] = ["Geçerli bir telefon numarası girin."] }))
            .RequireAuthorization(Policies.Owner);

        return app;
    }

    private static IResult ToResult(ChangeOutcome outcome, bool created = false) => outcome switch
    {
        ChangeOutcome.Applied a when created =>
            TypedResults.Created((string?)null, new ChangeResponse(a.Id, a.CancelledAppointmentIds)),
        ChangeOutcome.Applied a => TypedResults.Ok(new ChangeResponse(a.Id, a.CancelledAppointmentIds)),
        ChangeOutcome.Conflicts c => TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Bu değişiklik mevcut randevularla çakışıyor. Onaylarsanız bu randevular iptal edilip müşterilere haber verilecek.",
            extensions: new Dictionary<string, object?> { ["code"] = "conflicts", ["conflicts"] = c.Appointments }),
        ChangeOutcome.Invalid i => TypedResults.ValidationProblem(i.Errors),
        ChangeOutcome.Forbidden => TypedResults.Forbid(),
        ChangeOutcome.NotFound => TypedResults.NotFound(),
        _ => throw new InvalidOperationException($"Unhandled outcome {outcome}"),
    };
}
