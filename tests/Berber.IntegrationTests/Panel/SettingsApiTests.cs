using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Berber.IntegrationTests.Auth;
using Microsoft.EntityFrameworkCore;
using static Berber.IntegrationTests.TestData;

namespace Berber.IntegrationTests.Panel;

[Collection("api")]
public sealed class SettingsApiTests(ApiFactory factory)
{
    // ---- services ----

    [Fact]
    public async Task Owner_creates_and_updates_a_service()
    {
        var owner = await PanelClient.OwnerAsync(factory);
        var name = $"Sakal {Guid.NewGuid():N}"[..14];

        var created = await owner.Http.PostAsJsonAsync("/api/panel/services",
            new { name, durationMinutes = 20, priceTry = 150 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var service = (await created.Content.ReadFromJsonAsync<ServiceRow>())!;

        var updated = await owner.Http.PutAsJsonAsync($"/api/panel/services/{service.Id}",
            new { name, durationMinutes = 25, priceTry = 175.5, isActive = false });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var list = await owner.Http.GetFromJsonAsync<List<ServiceRow>>("/api/panel/services");
        var row = list!.Single(s => s.Id == service.Id);
        Assert.Equal(25, row.DurationMinutes);
        Assert.Equal(175.5m, row.PriceTry);
        Assert.False(row.IsActive); // inactive services stay listed in the panel
    }

    [Theory]
    [InlineData("", 30, 100, "name")]
    [InlineData("Kesim", 0, 100, "durationMinutes")]
    [InlineData("Kesim", 7, 100, "durationMinutes")] // must be a multiple of 5
    [InlineData("Kesim", 30, -1, "priceTry")]
    public async Task Invalid_service_is_rejected(string name, int duration, decimal price, string field)
    {
        var owner = await PanelClient.OwnerAsync(factory);

        var response = await owner.Http.PostAsJsonAsync("/api/panel/services",
            new { name, durationMinutes = duration, priceTry = price });

        await AssertValidationErrorAsync(response, field);
    }

    [Fact]
    public async Task Barber_cannot_manage_services_or_shop_settings()
    {
        var (barber, _) = await PanelClient.NewBarberAsync(factory);

        var service = await barber.Http.PostAsJsonAsync("/api/panel/services",
            new { name = "Yetkisiz", durationMinutes = 30, priceTry = 100 });
        var shop = await barber.Http.PutAsJsonAsync("/api/panel/settings/shop", new { name = "Yetkisiz" });

        Assert.Equal(HttpStatusCode.Forbidden, service.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, shop.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await barber.Http.GetAsync("/api/panel/services")).StatusCode);
    }

    // ---- shop settings ----

    [Fact]
    public async Task Owner_updates_shop_settings_and_bad_values_are_rejected()
    {
        var owner = await PanelClient.OwnerAsync(factory);
        var original = (await owner.Http.GetFromJsonAsync<JsonElement>("/api/panel/settings/shop"))!;
        try
        {
            var changed = Settings(original, name: "Yeni Dükkân Adı", phone: "0212 555 44 33");
            var ok = await owner.Http.PutAsJsonAsync("/api/panel/settings/shop", changed);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            var publicInfo = await factory.CreateClient().GetFromJsonAsync<JsonElement>("/api/public/shop");
            Assert.Equal("Yeni Dükkân Adı", publicInfo.GetProperty("name").GetString());

            var badZone = await owner.Http.PutAsJsonAsync("/api/panel/settings/shop",
                Settings(original, timeZoneId: "Mars/Olympus"));
            await AssertValidationErrorAsync(badZone, "timeZoneId");

            var badHorizon = await owner.Http.PutAsJsonAsync("/api/panel/settings/shop",
                Settings(original, bookingHorizonDays: 0));
            await AssertValidationErrorAsync(badHorizon, "bookingHorizonDays");
        }
        finally
        {
            // Other tests depend on the default rules (time zone, lead time, horizon).
            await owner.Http.PutAsJsonAsync("/api/panel/settings/shop", Settings(original));
        }
    }

    // ---- barber profile ----

    [Fact]
    public async Task Owner_changes_barber_name_and_services()
    {
        var a = await SeedServiceAsync(factory);
        var b = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [a.Id]);
        var owner = await PanelClient.OwnerAsync(factory);

        var response = await owner.Http.PutAsJsonAsync($"/api/panel/barbers/{barber.Id}",
            new { displayName = "Usta Ali", isActive = true, serviceIds = new[] { b.Id } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await owner.Http.GetFromJsonAsync<BarberDetail>($"/api/panel/barbers/{barber.Id}");
        Assert.Equal("Usta Ali", detail!.DisplayName);
        Assert.Equal([b.Id], detail.ServiceIds);
        Assert.Equal(7, detail.WorkingHours.Count);
    }

    [Fact]
    public async Task Barber_sees_own_profile_but_not_others()
    {
        var service = await SeedServiceAsync(factory);
        var (me, myId) = await PanelClient.NewBarberAsync(factory);
        var other = await SeedBarberAsync(factory, [service.Id]);

        Assert.Equal(HttpStatusCode.OK, (await me.Http.GetAsync($"/api/panel/barbers/{myId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await me.Http.GetAsync($"/api/panel/barbers/{other.Id}")).StatusCode);
    }

    [Fact]
    public async Task Barber_sets_own_weekly_schedule()
    {
        var (me, myId) = await PanelClient.NewBarberAsync(factory);

        var response = await me.Http.PutAsJsonAsync($"/api/panel/barbers/{myId}/schedule", new
        {
            workingHours = new[]
            {
                new { dayOfWeek = "Monday", start = "09:00", end = "13:00" },
                new { dayOfWeek = "Monday", start = "14:00", end = "19:00" },
                new { dayOfWeek = "Saturday", start = "10:00", end = "16:00" },
            },
            breaks = new[] { new { dayOfWeek = "Saturday", start = "12:30", end = "13:00" } },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var db = factory.CreateDbContext();
        Assert.Equal(3, await db.WorkingHours.CountAsync(w => w.BarberId == myId));
        Assert.Equal(1, await db.BreakPeriods.CountAsync(b => b.BarberId == myId));
    }

    [Fact]
    public async Task Overlapping_or_reversed_windows_are_rejected()
    {
        var (me, myId) = await PanelClient.NewBarberAsync(factory);

        var overlapping = await me.Http.PutAsJsonAsync($"/api/panel/barbers/{myId}/schedule", new
        {
            workingHours = new[]
            {
                new { dayOfWeek = "Monday", start = "09:00", end = "13:00" },
                new { dayOfWeek = "Monday", start = "12:00", end = "18:00" },
            },
            breaks = Array.Empty<object>(),
        });
        var reversed = await me.Http.PutAsJsonAsync($"/api/panel/barbers/{myId}/schedule", new
        {
            workingHours = new[] { new { dayOfWeek = "Monday", start = "18:00", end = "09:00" } },
            breaks = Array.Empty<object>(),
        });

        await AssertValidationErrorAsync(overlapping, "workingHours");
        await AssertValidationErrorAsync(reversed, "workingHours");
    }

    // ---- helpers ----

    private static object Settings(JsonElement original, string? name = null, string? phone = null,
        string? timeZoneId = null, int? bookingHorizonDays = null) => new
    {
        name = name ?? original.GetProperty("name").GetString(),
        address = original.GetProperty("address").GetString(),
        phone = phone ?? original.GetProperty("phone").GetString(),
        timeZoneId = timeZoneId ?? original.GetProperty("timeZoneId").GetString(),
        cancellationCutoffHours = original.GetProperty("cancellationCutoffHours").GetInt32(),
        bookingHorizonDays = bookingHorizonDays ?? original.GetProperty("bookingHorizonDays").GetInt32(),
        minLeadMinutes = original.GetProperty("minLeadMinutes").GetInt32(),
        retentionMonths = original.GetProperty("retentionMonths").GetInt32(),
    };

    internal static async Task AssertValidationErrorAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty(field, out _),
            $"Expected a validation error for '{field}', got: {problem.RootElement}");
    }

    private sealed record ServiceRow(Guid Id, string Name, int DurationMinutes, decimal PriceTry, bool IsActive);
    private sealed record Window(string DayOfWeek, string Start, string End);
    private sealed record BarberDetail(Guid Id, string DisplayName, bool IsActive, List<Guid> ServiceIds, List<Window> WorkingHours);
}
