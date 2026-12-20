using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Berber.Api.Common;
using Berber.Api.Domain;
using Microsoft.EntityFrameworkCore;
using static Berber.IntegrationTests.TestData;

namespace Berber.IntegrationTests.Manage;

[Collection("api")]
public sealed class ManageApiTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Get_returns_appointment_details()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var token = await BookAsync(service.Id, barber.Id, At("10:00"));

        var details = await _client.GetFromJsonAsync<Details>($"/api/manage/{token}");

        Assert.NotNull(details);
        Assert.Equal("Booked", details.Status);
        Assert.Equal(At("10:00"), details.StartUtc);
        Assert.Equal(barber.Id, details.BarberId);
        Assert.Equal(service.Name, details.ServiceName);
        Assert.True(details.CanChange);
    }

    [Fact]
    public async Task Unknown_token_returns_404()
    {
        var (token, _) = TokenService.Create();

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/manage/{token}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"/api/manage/{token}/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task Cancel_sets_CancelledByCustomer_and_enqueues_notification()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var token = await BookAsync(service.Id, barber.Id, At("11:00"));

        var response = await _client.PostAsync($"/api/manage/{token}/cancel", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var appointment = await LoadAsync(token);
        Assert.Equal(AppointmentStatus.CancelledByCustomer, appointment.Status);
        await using var db = factory.CreateDbContext();
        Assert.Equal(2, await db.OutboxMessages.CountAsync(
            m => m.AppointmentId == appointment.Id && m.Kind == NotificationKind.CancelledByCustomer));

        // The slot is free again for someone else.
        var rebook = await BookAsync(service.Id, barber.Id, At("11:00"));
        Assert.NotEmpty(rebook);
    }

    [Fact]
    public async Task Cancel_twice_returns_409_not_active()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var token = await BookAsync(service.Id, barber.Id, At("11:30"));
        await _client.PostAsync($"/api/manage/{token}/cancel", null);

        var again = await _client.PostAsync($"/api/manage/{token}/cancel", null);

        await AssertProblemAsync(again, HttpStatusCode.Conflict, "not_active");
    }

    [Fact]
    public async Task Cancel_within_cutoff_returns_409_with_shop_phone()
    {
        await using (var db = factory.CreateDbContext())
        {
            await db.ShopSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.Phone, "0212 555 12 34"));
        }

        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var (token, _) = TokenService.Create();
        await SeedAppointmentAsync(factory, barber.Id, service.Id, DateTimeOffset.UtcNow.AddMinutes(90), manageToken: token);

        var details = await _client.GetFromJsonAsync<Details>($"/api/manage/{token}");
        var cancel = await _client.PostAsync($"/api/manage/{token}/cancel", null);
        var reschedule = await _client.PostAsJsonAsync($"/api/manage/{token}/reschedule", new { startUtc = At("15:00") });

        Assert.False(details!.CanChange);
        using var problem = await AssertProblemAsync(cancel, HttpStatusCode.Conflict, "cutoff_passed");
        Assert.Equal("0212 555 12 34", problem.RootElement.GetProperty("shopPhone").GetString());
        await AssertProblemAsync(reschedule, HttpStatusCode.Conflict, "cutoff_passed");
        Assert.Equal(AppointmentStatus.Booked, (await LoadAsync(token)).Status);
    }

    [Fact]
    public async Task Reschedule_overlapping_own_old_slot_succeeds()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var token = await BookAsync(service.Id, barber.Id, At("10:00"));

        var response = await _client.PostAsJsonAsync($"/api/manage/{token}/reschedule", new { startUtc = At("10:15") });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var appointment = await LoadAsync(token);
        Assert.Equal(At("10:15"), appointment.StartUtc);
        Assert.Equal(At("10:45"), appointment.EndUtc);
        Assert.Equal(AppointmentStatus.Booked, appointment.Status);
    }

    [Fact]
    public async Task Manage_slots_include_times_overlapping_own_appointment()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var token = await BookAsync(service.Id, barber.Id, At("10:00"));

        var slots = await _client.GetFromJsonAsync<List<Slot>>($"/api/manage/{token}/slots?date={BookingDay:yyyy-MM-dd}");

        var starts = slots!.Select(s => s.StartUtc).ToList();
        Assert.Contains(At("09:45"), starts);
        Assert.Contains(At("10:00"), starts);
        Assert.Contains(At("10:15"), starts);
    }

    [Fact]
    public async Task Reschedule_keeps_specific_barber()
    {
        var service = await SeedServiceAsync(factory);
        var chosen = await SeedBarberAsync(factory, [service.Id]);
        await SeedBarberAsync(factory, [service.Id]); // another barber who is free at 14:00
        var token = await BookAsync(service.Id, chosen.Id, At("10:00"));
        await SeedAppointmentAsync(factory, chosen.Id, service.Id, At("14:00"));

        var toBusy = await _client.PostAsJsonAsync($"/api/manage/{token}/reschedule", new { startUtc = At("14:00") });
        var toFree = await _client.PostAsJsonAsync($"/api/manage/{token}/reschedule", new { startUtc = At("15:00") });

        await AssertProblemAsync(toBusy, HttpStatusCode.Conflict, "slot_taken");
        Assert.Equal(HttpStatusCode.OK, toFree.StatusCode);
        var appointment = await LoadAsync(token);
        Assert.Equal(chosen.Id, appointment.BarberId);
        Assert.Equal(At("15:00"), appointment.StartUtc);
    }

    [Fact]
    public async Task Reschedule_any_barber_may_reassign()
    {
        var service = await SeedServiceAsync(factory);
        var first = await SeedBarberAsync(factory, [service.Id]);
        var second = await SeedBarberAsync(factory, [service.Id]);
        var token = await BookAsync(service.Id, barberId: null, At("10:00"));
        var assigned = (await LoadAsync(token)).BarberId;
        var other = assigned == first.Id ? second.Id : first.Id;
        await SeedAppointmentAsync(factory, assigned, service.Id, At("14:00"));

        var response = await _client.PostAsJsonAsync($"/api/manage/{token}/reschedule", new { startUtc = At("14:00") });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var appointment = await LoadAsync(token);
        Assert.Equal(other, appointment.BarberId);
        Assert.True(appointment.WasAnyBarber);
    }

    [Fact]
    public async Task Reschedule_any_barber_stays_with_current_barber_when_free()
    {
        var service = await SeedServiceAsync(factory);
        await SeedBarberAsync(factory, [service.Id]);
        await SeedBarberAsync(factory, [service.Id]);
        var token = await BookAsync(service.Id, barberId: null, At("10:00"));
        var assigned = (await LoadAsync(token)).BarberId;

        await _client.PostAsJsonAsync($"/api/manage/{token}/reschedule", new { startUtc = At("16:00") });

        Assert.Equal(assigned, (await LoadAsync(token)).BarberId);
    }

    [Fact]
    public async Task Reschedule_enqueues_notification_with_new_time()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var token = await BookAsync(service.Id, barber.Id, At("10:00"));

        await _client.PostAsJsonAsync($"/api/manage/{token}/reschedule", new { startUtc = At("17:00") });

        var appointment = await LoadAsync(token);
        await using var db = factory.CreateDbContext();
        var messages = await db.OutboxMessages
            .Where(m => m.AppointmentId == appointment.Id && m.Kind == NotificationKind.Rescheduled)
            .ToListAsync();
        Assert.Equal(2, messages.Count);
        Assert.All(messages, m => Assert.Contains("17:00", m.Body));
    }

    [Fact]
    public async Task Reschedule_outside_working_hours_returns_409()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var token = await BookAsync(service.Id, barber.Id, At("10:00"));

        var response = await _client.PostAsJsonAsync($"/api/manage/{token}/reschedule", new { startUtc = At("21:00") });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "slot_taken");
        Assert.Equal(At("10:00"), (await LoadAsync(token)).StartUtc);
    }

    // ---- helpers ----

    private async Task<string> BookAsync(Guid serviceId, Guid? barberId, DateTimeOffset startUtc)
    {
        var response = await _client.PostAsJsonAsync("/api/public/appointments", new
        {
            serviceId, barberId, startUtc,
            name = "Ayşe Yılmaz", phone = RandomPhone(), email = "ayse@example.com", kvkkConsent = true,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Booked>();
        return body!.ManageToken;
    }

    private async Task<Appointment> LoadAsync(string token)
    {
        var hash = TokenService.Hash(token);
        await using var db = factory.CreateDbContext();
        return await db.Appointments.AsNoTracking().SingleAsync(a => a.ManageTokenHash == hash);
    }

    private static async Task<JsonDocument> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
        return problem;
    }

    private sealed record Booked(string ManageToken);
    private sealed record Slot(DateTimeOffset StartUtc);
    private sealed record Details(
        string Status, DateTimeOffset StartUtc, Guid BarberId, string ServiceName, bool CanChange);
}
