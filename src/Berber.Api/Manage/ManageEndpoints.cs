using Microsoft.AspNetCore.Http.HttpResults;

namespace Berber.Api.Manage;

public static class ManageEndpoints
{
    public static IEndpointRouteBuilder MapManageEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/manage/{token}").WithTags("Manage by link");

        api.MapGet("", async (string token, ManageService manage, CancellationToken ct) =>
            ToHttp(await manage.GetAsync(token, ct)));

        api.MapGet("/slots", async Task<Results<Ok<List<ManageSlotResponse>>, NotFound>> (
            string token, DateOnly date, ManageService manage, CancellationToken ct) =>
            await manage.GetSlotsAsync(token, date, ct) is { } slots ? TypedResults.Ok(slots) : TypedResults.NotFound());

        api.MapPost("/cancel", async (string token, ManageService manage, CancellationToken ct) =>
            ToHttp(await manage.CancelAsync(token, ct)));

        api.MapPost("/reschedule", async (string token, RescheduleRequest request, ManageService manage, CancellationToken ct) =>
            ToHttp(await manage.RescheduleAsync(token, request.StartUtc, ct)));

        return app;
    }

    private static Results<Ok<ManageDetailsResponse>, NotFound, ProblemHttpResult> ToHttp(ManageOutcome outcome) =>
        outcome switch
        {
            ManageOutcome.Ok ok => TypedResults.Ok(ok.Details),
            ManageOutcome.NotFound => TypedResults.NotFound(),
            ManageOutcome.NotActive => Problem("not_active", "Bu randevu artık aktif değil."),
            ManageOutcome.CutoffPassed c => Problem("cutoff_passed",
                $"Randevuya {c.CutoffHours} saatten az kaldığı için değişiklik online yapılamıyor. Lütfen dükkânı arayın.",
                ("shopPhone", c.ShopPhone)),
            ManageOutcome.SlotTaken => Problem("slot_taken", "Bu saat uygun değil. Lütfen başka bir saat seçin."),
            _ => throw new InvalidOperationException("Unknown manage outcome."),
        };

    private static ProblemHttpResult Problem(string code, string title, params (string Key, object? Value)[] extra)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        foreach (var (key, value) in extra)
        {
            extensions[key] = value;
        }

        return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, extensions: extensions);
    }
}
