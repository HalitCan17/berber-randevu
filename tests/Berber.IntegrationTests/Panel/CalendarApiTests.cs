using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Berber.Api.Common;
using Berber.Api.Domain;
using Berber.IntegrationTests.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Berber.IntegrationTests.TestData;

namespace Berber.IntegrationTests.Panel;

[Collection("api")]
public sealed class CalendarApiTests(ApiFactory factory)
{
    private static string Range(DateTimeOffset from, DateTimeOffset to) =>
        $"from={Uri.EscapeDataString(from.ToString("O"))}&to={Uri.EscapeDataString(to.ToString("O"))}";

    private static readonly string Day = Range(At("00:00"), At("00:00").AddDays(1));

    // ---- calendar ----

    [Fact]
    public async Task Barber_sees_only_own_calendar()
    {
        var service = await SeedServiceAsync(factory);
        var (me, myId) = await PanelClient.NewBarberAsync(factory);
        var other = await SeedBarberAsync(factory, [service.Id]);
        var mine = await SeedAppointmentAsync(factory, myId, service.Id, At("10:00"));
        var theirs = await SeedAppointmentAsync(factory, other.Id, service.Id, At("10:00"));

        var list = await me.Http.GetFromJsonAsync<List<Row>>($"/api/panel/appointments?{Day}");
        var asking = await me.Http.GetAsync($"/api/panel/appointments?{Day}&barberId={other.Id}");

        Assert.Contains(list!, a => a.Id == mine.Id);
        Assert.DoesNotContain(list!, a => a.Id == theirs.Id);
        Assert.Equal(HttpStatusCode.Forbidden, asking.StatusCode);
    }

    [Fact]
    public async Task Owner_sees_every_barber_and_can_filter()
    {
        var service = await SeedServiceAsync(factory);
        var a = await SeedBarberAsync(factory, [service.Id]);
        var b = await SeedBarberAsync(factory, [service.Id]);
        var ofA = await SeedAppointmentAsync(factory, a.Id, service.Id, At("11:00"));
        var ofB = await SeedAppointmentAsync(factory, b.Id, service.Id, At("11:00"));
        var nextWeek = await SeedAppointmentAsync(factory, a.Id, service.Id, At("11:00").AddDays(7));
        var owner = await PanelClient.OwnerAsync(factory);

        var all = await owner.Http.GetFromJsonAsync<List<Row>>($"/api/panel/appointments?{Day}");
        var onlyA = await owner.Http.GetFromJsonAsync<List<Row>>($"/api/panel/appointments?{Day}&barberId={a.Id}");

        Assert.Contains(all!, x => x.Id == ofA.Id);
        Assert.Contains(all!, x => x.Id == ofB.Id);
        Assert.DoesNotContain(all!, x => x.Id == nextWeek.Id); // outside the requested range
        Assert.All(onlyA!, x => Assert.Equal(a.Id, x.BarberId));
        var row = onlyA!.Single(x => x.Id == ofA.Id);
        Assert.Equal(service.Name, row.ServiceName);
        Assert.Equal("Booked", row.Status);
    }

    [Fact]
    public async Task Calendar_range_is_validated()
    {
        var owner = await PanelClient.OwnerAsync(factory);

        var reversed = await owner.Http.GetAsync($"/api/panel/appointments?{Range(At("12:00"), At("10:00"))}");
        var tooLong = await owner.Http.GetAsync($"/api/panel/appointments?{Range(At("10:00"), At("10:00").AddDays(70))}");

        Assert.Equal(HttpStatusCode.BadRequest, reversed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task Panel_barbers_lists_all_for_owner_and_only_self_for_barber()
    {
        var (barber, barberId) = await PanelClient.NewBarberAsync(factory);
        var owner = await PanelClient.OwnerAsync(factory);

        var forOwner = await owner.Http.GetFromJsonAsync<List<IdOnly>>("/api/panel/barbers");
        var forBarber = await barber.Http.GetFromJsonAsync<List<IdOnly>>("/api/panel/barbers");

        Assert.Contains(forOwner!, b => b.Id == barberId);
        Assert.Equal([barberId], forBarber!.Select(b => b.Id).ToList());
    }

    // ---- status changes ----

    [Fact]
    public async Task Past_appointment_can_be_marked_completed_or_no_show()
    {
        var service = await SeedServiceAsync(factory);
        var (me, myId) = await PanelClient.NewBarberAsync(factory);
        var past = await SeedAppointmentAsync(factory, myId, service.Id, DateTimeOffset.UtcNow.AddHours(-2));

        var noShow = await me.Http.PatchAsJsonAsync($"/api/panel/appointments/{past.Id}/status", new { status = "NoShow" });
        var corrected = await me.Http.PatchAsJsonAsync($"/api/panel/appointments/{past.Id}/status", new { status = "Completed" });

        Assert.Equal(HttpStatusCode.OK, noShow.StatusCode);
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        Assert.Equal(AppointmentStatus.Completed, await StatusAsync(past.Id));
    }

    [Fact]
    public async Task Future_appointment_cannot_be_marked_completed()
    {
        var service = await SeedServiceAsync(factory);
        var (me, myId) = await PanelClient.NewBarberAsync(factory);
        var future = await SeedAppointmentAsync(factory, myId, service.Id, At("12:00"));

        var response = await me.Http.PatchAsJsonAsync($"/api/panel/appointments/{future.Id}/status", new { status = "Completed" });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "too_early");
        Assert.Equal(AppointmentStatus.Booked, await StatusAsync(future.Id));
    }

    [Fact]
    public async Task Cancel_by_shop_frees_slot_and_notifies_with_manage_link()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var booked = await BookAsync(service.Id, barber.Id, At("13:00"));
        var owner = await PanelClient.OwnerAsync(factory);

        var response = await owner.Http.PatchAsJsonAsync(
            $"/api/panel/appointments/{booked.Id}/status", new { status = "CancelledByShop" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AppointmentStatus.CancelledByShop, await StatusAsync(booked.Id));
        await using var db = factory.CreateDbContext();
        var messages = await db.OutboxMessages
            .Where(m => m.AppointmentId == booked.Id && m.Kind == NotificationKind.CancelledByShop).ToListAsync();
        Assert.Equal(2, messages.Count);
        Assert.All(messages, m => Assert.Contains(booked.ManageToken, m.Body)); // rebuilt from the encrypted copy

        var rebook = await BookAsync(service.Id, barber.Id, At("13:00"));
        Assert.NotEqual(booked.Id, rebook.Id);
    }

    [Fact]
    public async Task Cancelled_appointment_cannot_change_status_again()
    {
        var service = await SeedServiceAsync(factory);
        var (me, myId) = await PanelClient.NewBarberAsync(factory);
        var appointment = await SeedAppointmentAsync(factory, myId, service.Id, DateTimeOffset.UtcNow.AddHours(-3));
        await me.Http.PatchAsJsonAsync($"/api/panel/appointments/{appointment.Id}/status", new { status = "CancelledByShop" });

        var response = await me.Http.PatchAsJsonAsync(
            $"/api/panel/appointments/{appointment.Id}/status", new { status = "Completed" });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "invalid_transition");
    }

    [Fact]
    public async Task Barber_cannot_change_another_barbers_appointment()
    {
        var service = await SeedServiceAsync(factory);
        var (me, _) = await PanelClient.NewBarberAsync(factory);
        var other = await SeedBarberAsync(factory, [service.Id]);
        var theirs = await SeedAppointmentAsync(factory, other.Id, service.Id, At("14:00"));

        var response = await me.Http.PatchAsJsonAsync(
            $"/api/panel/appointments/{theirs.Id}/status", new { status = "CancelledByShop" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(AppointmentStatus.Booked, await StatusAsync(theirs.Id));
    }

    // ---- manual bookings ----

    [Fact]
    public async Task Manual_booking_without_email_notifies_by_sms_only()
    {
        var service = await SeedServiceAsync(factory);
        var (me, myId) = await PanelClient.NewBarberAsync(factory);
        await OfferAsync(myId, service.Id);

        var response = await me.Http.PostAsJsonAsync("/api/panel/appointments", new
        {
            serviceId = service.Id, barberId = myId, startUtc = At("15:10"), // off the 15-minute grid: staff may
            name = "Telefon Müşterisi", phone = "0533 444 55 66",
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<IdOnly>();
        await using var db = factory.CreateDbContext();
        var saved = await db.Appointments.SingleAsync(a => a.Id == created!.Id);
        Assert.Null(saved.CustomerEmail);
        Assert.Equal("+905334445566", saved.CustomerPhone);
        Assert.False(saved.WasAnyBarber);
        var channels = await db.OutboxMessages.Where(m => m.AppointmentId == saved.Id).Select(m => m.Channel).ToListAsync();
        Assert.Equal(["sms"], channels);
    }

    [Fact]
    public async Task Manual_booking_respects_overlap()
    {
        var service = await SeedServiceAsync(factory);
        var (me, myId) = await PanelClient.NewBarberAsync(factory);
        await OfferAsync(myId, service.Id);
        await SeedAppointmentAsync(factory, myId, service.Id, At("16:00"));

        var response = await me.Http.PostAsJsonAsync("/api/panel/appointments", new
        {
            serviceId = service.Id, barberId = myId, startUtc = At("16:15"), name = "Çakışan", phone = RandomPhone(),
        });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "slot_taken");
    }

    [Fact]
    public async Task Barber_cannot_create_manual_booking_for_another_barber()
    {
        var service = await SeedServiceAsync(factory);
        var (me, _) = await PanelClient.NewBarberAsync(factory);
        var other = await SeedBarberAsync(factory, [service.Id]);

        var response = await me.Http.PostAsJsonAsync("/api/panel/appointments", new
        {
            serviceId = service.Id, barberId = other.Id, startUtc = At("17:00"), name = "Başkası", phone = RandomPhone(),
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Online_booking_stores_an_encrypted_token_that_decrypts_to_the_link_token()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var booked = await BookAsync(service.Id, barber.Id, At("09:00"));

        await using var db = factory.CreateDbContext();
        var saved = await db.Appointments.SingleAsync(a => a.Id == booked.Id);
        var protector = factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Berber.ManageToken.v1");
        Assert.NotNull(saved.ManageTokenProtected);
        Assert.DoesNotContain(booked.ManageToken, saved.ManageTokenProtected); // not plain text
        Assert.Equal(booked.ManageToken, protector.Unprotect(saved.ManageTokenProtected!));
        Assert.Equal(TokenService.Hash(booked.ManageToken), saved.ManageTokenHash);
    }

    // ---- helpers ----

    private async Task<Booked> BookAsync(Guid serviceId, Guid barberId, DateTimeOffset startUtc)
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/public/appointments", new
        {
            serviceId, barberId, startUtc,
            name = "Online Müşteri", phone = RandomPhone(), email = "online@example.com", kvkkConsent = true,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Booked>())!;
    }

    private async Task OfferAsync(Guid barberId, Guid serviceId)
    {
        await using var db = factory.CreateDbContext();
        db.BarberServices.Add(new BarberService { BarberId = barberId, ServiceId = serviceId });
        await db.SaveChangesAsync();
    }

    private async Task<AppointmentStatus> StatusAsync(Guid id)
    {
        await using var db = factory.CreateDbContext();
        return await db.Appointments.Where(a => a.Id == id).Select(a => a.Status).SingleAsync();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
    }

    private sealed record IdOnly(Guid Id);
    private sealed record Booked(Guid Id, string ManageToken);
    private sealed record Row(Guid Id, Guid BarberId, string ServiceName, string Status, string CustomerName);
}
