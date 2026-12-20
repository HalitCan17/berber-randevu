using Microsoft.AspNetCore.Http.HttpResults;

namespace Berber.Api.Booking;

public static class BookingEndpoints
{
    public const string RateLimitPolicy = "booking";

    public static IEndpointRouteBuilder MapBookingEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/public").WithTags("Public booking");

        api.MapGet("/shop", (BookingService booking, CancellationToken ct) => booking.GetShopAsync(ct));

        api.MapGet("/services", (BookingService booking, CancellationToken ct) => booking.ListServicesAsync(ct));

        api.MapGet("/barbers", (Guid serviceId, BookingService booking, CancellationToken ct) =>
            booking.ListBarbersAsync(serviceId, ct));

        api.MapGet("/slots", async Task<Results<Ok<List<SlotResponse>>, ValidationProblem, NotFound>> (
            Guid serviceId, string? barberId, DateOnly date, BookingService booking, CancellationToken ct) =>
        {
            Guid? barber = null;
            if (!string.IsNullOrEmpty(barberId) && barberId != "any")
            {
                if (!Guid.TryParse(barberId, out var parsed))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["barberId"] = ["Berber kimliği bir GUID ya da \"any\" olmalı."],
                    });
                }

                barber = parsed;
            }

            var slots = await booking.GetSlotsAsync(serviceId, barber, date, ct);
            return slots is null ? TypedResults.NotFound() : TypedResults.Ok(slots);
        });

        api.MapPost("/appointments", async Task<Results<Created<BookingResponse>, ValidationProblem, ProblemHttpResult>> (
            BookingRequest request, BookingService booking, CancellationToken ct) =>
        {
            return await booking.BookAsync(request, ct) switch
            {
                BookingOutcome.Created c => TypedResults.Created($"/api/manage/{c.Response.ManageToken}", c.Response),
                BookingOutcome.Invalid i => TypedResults.ValidationProblem(i.Errors),
                BookingOutcome.SlotTaken => Problem(StatusCodes.Status409Conflict, "slot_taken",
                    "Bu saat az önce doldu. Lütfen başka bir saat seçin."),
                BookingOutcome.LimitReached l => Problem(StatusCodes.Status422UnprocessableEntity, "limit_reached",
                    $"Bu telefon numarasıyla en fazla {l.Limit} ileri tarihli randevu alınabilir."),
                _ => throw new InvalidOperationException("Unknown booking outcome."),
            };
        }).RequireRateLimiting(RateLimitPolicy);

        return app;
    }

    /// <summary>RFC 7807 problem with a stable machine-readable "code" the frontend can switch on.</summary>
    private static ProblemHttpResult Problem(int status, string code, string title) =>
        TypedResults.Problem(statusCode: status, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
