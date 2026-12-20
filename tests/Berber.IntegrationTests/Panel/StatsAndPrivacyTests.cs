using System.Net;
using System.Net.Http.Json;
using Berber.Api.Domain;
using Berber.IntegrationTests.Auth;
using Microsoft.EntityFrameworkCore;
using static Berber.IntegrationTests.TestData;

namespace Berber.IntegrationTests.Panel;

[Collection("api")]
public sealed class StatsAndPrivacyTests(ApiFactory factory)
{
    // ---- statistics ----

    [Fact]
    public async Task Stats_count_statuses_no_show_rate_revenue_and_top_services()
    {
        var cut = await SeedServiceAsync(factory); // 300 TL
        var beard = await SeedServiceAsync(factory);
        var (me, myId) = await PanelClient.NewBarberAsync(factory);
        var day = DateTimeOffset.UtcNow.AddDays(-2);
        await SeedWithStatusAsync(myId, cut.Id, day.AddHours(0), AppointmentStatus.Completed);
        await SeedWithStatusAsync(myId, cut.Id, day.AddHours(1), AppointmentStatus.Completed);
        await SeedWithStatusAsync(myId, cut.Id, day.AddHours(2), AppointmentStatus.Completed);
        await SeedWithStatusAsync(myId, beard.Id, day.AddHours(3), AppointmentStatus.NoShow);
        await SeedWithStatusAsync(myId, beard.Id, day.AddHours(4), AppointmentStatus.CancelledByCustomer);
        await SeedWithStatusAsync(myId, cut.Id, day.AddDays(-30), AppointmentStatus.Completed); // outside the range
        var range = $"from={Uri.EscapeDataString(day.AddDays(-1).ToString("O"))}&to={Uri.EscapeDataString(day.AddDays(1).ToString("O"))}";

        var stats = await me.Http.GetFromJsonAsync<Stats>($"/api/panel/stats?{range}");

        Assert.Equal(5, stats!.Total);
        Assert.Equal(3, stats.Completed);
        Assert.Equal(1, stats.NoShow);
        Assert.Equal(1, stats.CancelledByCustomer);
        Assert.Equal(0.25, stats.NoShowRate, precision: 3); // 1 of 4 that were due to happen
        Assert.Equal(900m, stats.RevenueTry); // 3 completed x 300
        Assert.Equal(cut.Id, stats.TopServices[0].ServiceId);
        Assert.Equal(3, stats.TopServices[0].Count);
        var mine = Assert.Single(stats.PerBarber); // a barber only sees their own numbers
        Assert.Equal(myId, mine.BarberId);
    }

    [Fact]
    public async Task Owner_can_filter_stats_by_barber()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var when = DateTimeOffset.UtcNow.AddDays(-1);
        await SeedWithStatusAsync(barber.Id, service.Id, when, AppointmentStatus.Completed);
        var owner = await PanelClient.OwnerAsync(factory);
        var range = $"from={Uri.EscapeDataString(when.AddHours(-1).ToString("O"))}&to={Uri.EscapeDataString(when.AddHours(1).ToString("O"))}";

        var stats = await owner.Http.GetFromJsonAsync<Stats>($"/api/panel/stats?{range}&barberId={barber.Id}");

        Assert.Equal(1, stats!.Total);
        Assert.Equal(barber.Id, Assert.Single(stats.PerBarber).BarberId);
    }

    // ---- KVKK: delete a customer's data on request ----

    [Fact]
    public async Task Anonymize_removes_personal_data_cancels_future_bookings_and_purges_messages()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var phone = RandomPhone();
        var past = await SeedWithStatusAsync(barber.Id, service.Id, DateTimeOffset.UtcNow.AddDays(-5), AppointmentStatus.Completed, phone);
        var future = await SeedAppointmentAsync(factory, barber.Id, service.Id, At("17:00"), phone: phone);
        var someoneElse = await SeedAppointmentAsync(factory, barber.Id, service.Id, At("17:30"));
        await using (var db = factory.CreateDbContext())
        {
            db.OutboxMessages.Add(new OutboxMessage
            {
                Id = Guid.NewGuid(), Channel = "sms", To = phone, Body = "Randevunuz onaylandı",
                Kind = NotificationKind.Confirmation, AppointmentId = future.Id, DueUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var owner = await PanelClient.OwnerAsync(factory);
        var national = "0" + phone[3..]; // the owner may type the number in any common format
        var response = await owner.Http.PostAsJsonAsync("/api/panel/customers/anonymize", new { phone = national });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<AnonymizeResult>();
        Assert.Equal(2, result!.AnonymizedAppointments);
        Assert.Equal(1, result.CancelledAppointments);

        await using var check = factory.CreateDbContext();
        foreach (var id in new[] { past.Id, future.Id })
        {
            var a = await check.Appointments.SingleAsync(x => x.Id == id);
            Assert.NotEqual(phone, a.CustomerPhone);
            Assert.Null(a.CustomerEmail);
            Assert.Equal("Silinmiş müşteri", a.CustomerName);
            Assert.NotNull(a.AnonymizedUtc);
            Assert.Null(a.ManageTokenProtected);
        }

        Assert.Equal(AppointmentStatus.Completed, (await check.Appointments.SingleAsync(x => x.Id == past.Id)).Status);
        Assert.Equal(AppointmentStatus.CancelledByShop, (await check.Appointments.SingleAsync(x => x.Id == future.Id)).Status);
        Assert.False(await check.OutboxMessages.AnyAsync(m => m.To == phone));
        Assert.Equal("Mevcut Müşteri", (await check.Appointments.SingleAsync(x => x.Id == someoneElse.Id)).CustomerName);
    }

    [Fact]
    public async Task Only_owner_can_anonymize_and_phone_is_validated()
    {
        var (barber, _) = await PanelClient.NewBarberAsync(factory);
        var owner = await PanelClient.OwnerAsync(factory);

        var forbidden = await barber.Http.PostAsJsonAsync("/api/panel/customers/anonymize", new { phone = RandomPhone() });
        var invalid = await owner.Http.PostAsJsonAsync("/api/panel/customers/anonymize", new { phone = "12" });

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await SettingsApiTests.AssertValidationErrorAsync(invalid, "phone");
    }

    // ---- helpers ----

    private async Task<Appointment> SeedWithStatusAsync(
        Guid barberId, Guid serviceId, DateTimeOffset start, AppointmentStatus status, string? phone = null)
    {
        var appointment = await SeedAppointmentAsync(factory, barberId, serviceId, start, phone: phone);
        await using var db = factory.CreateDbContext();
        await db.Appointments.Where(a => a.Id == appointment.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status));
        return appointment;
    }

    private sealed record TopService(Guid ServiceId, string Name, int Count);
    private sealed record BarberStats(Guid BarberId, string Name, int Total, int Completed, int NoShow);
    private sealed record Stats(
        int Total, int Completed, int NoShow, int CancelledByCustomer, int CancelledByShop, int Upcoming,
        double NoShowRate, decimal RevenueTry, List<TopService> TopServices, List<BarberStats> PerBarber);
    private sealed record AnonymizeResult(int AnonymizedAppointments, int CancelledAppointments);
}
