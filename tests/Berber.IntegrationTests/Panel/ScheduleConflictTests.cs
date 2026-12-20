using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Berber.Api.Domain;
using Berber.IntegrationTests.Auth;
using Microsoft.EntityFrameworkCore;
using static Berber.IntegrationTests.TestData;

namespace Berber.IntegrationTests.Panel;

/// <summary>
/// Changes that would strand existing bookings are refused with the list of affected appointments,
/// and only applied (cancelling those appointments and notifying the customers) once confirmed.
/// </summary>
[Collection("api")]
public sealed class ScheduleConflictTests(ApiFactory factory)
{
    private static object MorningsOnly => new
    {
        workingHours = Enum.GetNames<DayOfWeek>().Select(d => new { dayOfWeek = d, start = "09:00", end = "12:00" }),
        breaks = Array.Empty<object>(),
    };

    [Fact]
    public async Task Schedule_change_that_strands_a_booking_is_refused_with_the_conflicts()
    {
        var (service, barber, afternoon) = await BarberWithBookingAsync("15:00");
        var owner = await PanelClient.OwnerAsync(factory);

        var response = await owner.Http.PutAsJsonAsync($"/api/panel/barbers/{barber.Id}/schedule", MorningsOnly);

        Assert.Contains(afternoon.Id, await ConflictIdsAsync(response));
        await using var db = factory.CreateDbContext();
        Assert.Equal(7, await db.WorkingHours.CountAsync(w => w.BarberId == barber.Id && w.End == new TimeOnly(18, 0)));
        Assert.Equal(AppointmentStatus.Booked, await StatusAsync(afternoon.Id));
        _ = service;
    }

    [Fact]
    public async Task Confirmed_schedule_change_cancels_conflicts_and_notifies_customers()
    {
        var (service, barber, afternoon) = await BarberWithBookingAsync("15:00");
        var morning = await SeedAppointmentAsync(factory, barber.Id, service.Id, At("10:00"));
        var owner = await PanelClient.OwnerAsync(factory);

        var response = await owner.Http.PutAsJsonAsync(
            $"/api/panel/barbers/{barber.Id}/schedule?cancelConflicts=true", MorningsOnly);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ChangeResult>();
        Assert.Equal([afternoon.Id], result!.CancelledAppointmentIds);
        Assert.Equal(AppointmentStatus.CancelledByShop, await StatusAsync(afternoon.Id));
        Assert.Equal(AppointmentStatus.Booked, await StatusAsync(morning.Id));
        await using var db = factory.CreateDbContext();
        Assert.True(await db.OutboxMessages.AnyAsync(m =>
            m.AppointmentId == afternoon.Id && m.Kind == NotificationKind.CancelledByShop));
        Assert.Equal(7, await db.WorkingHours.CountAsync(w => w.BarberId == barber.Id && w.End == new TimeOnly(12, 0)));
    }

    [Fact]
    public async Task Manual_booking_outside_hours_is_not_reported_when_hours_change()
    {
        // Staff deliberately booked 19:00, after closing. Changing other hours must not flag it.
        var (service, barber, _) = await BarberWithBookingAsync("10:00");
        var evening = await SeedAppointmentAsync(factory, barber.Id, service.Id, At("19:00"));
        var owner = await PanelClient.OwnerAsync(factory);

        var response = await owner.Http.PutAsJsonAsync($"/api/panel/barbers/{barber.Id}/schedule", MorningsOnly);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AppointmentStatus.Booked, await StatusAsync(evening.Id));
    }

    [Fact]
    public async Task Time_off_over_a_booking_needs_confirmation()
    {
        var (_, barber, booking) = await BarberWithBookingAsync("11:00");
        var owner = await PanelClient.OwnerAsync(factory);
        var timeOff = new { startUtc = At("10:00"), endUtc = At("13:00"), reason = "Doktor" };

        var first = await owner.Http.PostAsJsonAsync($"/api/panel/barbers/{barber.Id}/time-offs", timeOff);
        Assert.Contains(booking.Id, await ConflictIdsAsync(first));
        await using (var db = factory.CreateDbContext())
        {
            Assert.False(await db.TimeOffs.AnyAsync(t => t.BarberId == barber.Id));
        }

        var confirmed = await owner.Http.PostAsJsonAsync(
            $"/api/panel/barbers/{barber.Id}/time-offs?cancelConflicts=true", timeOff);

        Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
        Assert.Equal(AppointmentStatus.CancelledByShop, await StatusAsync(booking.Id));
        var slots = await factory.CreateClient().GetFromJsonAsync<List<JsonElement>>(
            $"/api/public/slots?serviceId={booking.ServiceId}&barberId={barber.Id}&date={BookingDay:yyyy-MM-dd}");
        Assert.DoesNotContain(slots!, s => s.GetProperty("startUtc").GetDateTimeOffset() == At("11:00"));
    }

    [Fact]
    public async Task Barber_adds_and_removes_own_time_off()
    {
        var (me, myId) = await PanelClient.NewBarberAsync(factory);

        var created = await me.Http.PostAsJsonAsync($"/api/panel/barbers/{myId}/time-offs",
            new { startUtc = At("09:00").AddDays(5), endUtc = At("18:00").AddDays(5), reason = "İzin" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<ChangeResult>())!.Id!.Value;

        Assert.Equal(HttpStatusCode.NoContent, (await me.Http.DeleteAsync($"/api/panel/time-offs/{id}")).StatusCode);
        await using var db = factory.CreateDbContext();
        Assert.False(await db.TimeOffs.AnyAsync(t => t.Id == id));
    }

    [Fact]
    public async Task Barber_cannot_change_another_barbers_schedule_or_time_off()
    {
        var service = await SeedServiceAsync(factory);
        var other = await SeedBarberAsync(factory, [service.Id]);
        var (me, _) = await PanelClient.NewBarberAsync(factory);

        var schedule = await me.Http.PutAsJsonAsync($"/api/panel/barbers/{other.Id}/schedule", MorningsOnly);
        var timeOff = await me.Http.PostAsJsonAsync($"/api/panel/barbers/{other.Id}/time-offs",
            new { startUtc = At("09:00"), endUtc = At("10:00") });

        Assert.Equal(HttpStatusCode.Forbidden, schedule.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, timeOff.StatusCode);
    }

    [Fact]
    public async Task Holiday_on_a_booked_day_needs_confirmation()
    {
        // A day far from the dates other tests use, so the shop-wide holiday doesn't affect them.
        var day = BookingDay.AddDays(20);
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var booking = await SeedAppointmentAsync(factory, barber.Id, service.Id, At(day, "14:00"));
        var owner = await PanelClient.OwnerAsync(factory);
        try
        {
            var first = await owner.Http.PutAsJsonAsync($"/api/panel/holidays/{day:yyyy-MM-dd}", new { name = "Bayram" });
            Assert.Contains(booking.Id, await ConflictIdsAsync(first));

            var confirmed = await owner.Http.PutAsJsonAsync(
                $"/api/panel/holidays/{day:yyyy-MM-dd}?cancelConflicts=true", new { name = "Bayram" });

            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
            Assert.Equal(AppointmentStatus.CancelledByShop, await StatusAsync(booking.Id));
            var holidays = await owner.Http.GetFromJsonAsync<List<JsonElement>>("/api/panel/holidays");
            Assert.Contains(holidays!, h => h.GetProperty("date").GetString() == day.ToString("yyyy-MM-dd"));
        }
        finally
        {
            Assert.Equal(HttpStatusCode.NoContent,
                (await owner.Http.DeleteAsync($"/api/panel/holidays/{day:yyyy-MM-dd}")).StatusCode);
        }
    }

    [Fact]
    public async Task Deactivating_a_barber_with_bookings_needs_confirmation()
    {
        var (service, barber, booking) = await BarberWithBookingAsync("12:00");
        var owner = await PanelClient.OwnerAsync(factory);
        var body = new { displayName = barber.DisplayName, isActive = false, serviceIds = new[] { service.Id } };

        var first = await owner.Http.PutAsJsonAsync($"/api/panel/barbers/{barber.Id}", body);
        Assert.Contains(booking.Id, await ConflictIdsAsync(first));

        var confirmed = await owner.Http.PutAsJsonAsync($"/api/panel/barbers/{barber.Id}?cancelConflicts=true", body);

        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Equal(AppointmentStatus.CancelledByShop, await StatusAsync(booking.Id));
    }

    [Fact]
    public async Task Removing_a_service_from_a_barber_flags_its_bookings()
    {
        var (service, barber, booking) = await BarberWithBookingAsync("16:00");
        var other = await SeedServiceAsync(factory);
        var owner = await PanelClient.OwnerAsync(factory);

        var response = await owner.Http.PutAsJsonAsync($"/api/panel/barbers/{barber.Id}",
            new { displayName = barber.DisplayName, isActive = true, serviceIds = new[] { other.Id } });

        Assert.Contains(booking.Id, await ConflictIdsAsync(response));
        _ = service;
    }

    // ---- helpers ----

    private async Task<(Service Service, Barber Barber, Appointment Booking)> BarberWithBookingAsync(string hhmm)
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var booking = await SeedAppointmentAsync(factory, barber.Id, service.Id, At(hhmm));
        return (service, barber, booking);
    }

    private static async Task<List<Guid>> ConflictIdsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("conflicts", problem.RootElement.GetProperty("code").GetString());
        return problem.RootElement.GetProperty("conflicts").EnumerateArray()
            .Select(c => c.GetProperty("id").GetGuid()).ToList();
    }

    private async Task<AppointmentStatus> StatusAsync(Guid id)
    {
        await using var db = factory.CreateDbContext();
        return await db.Appointments.Where(a => a.Id == id).Select(a => a.Status).SingleAsync();
    }

    private sealed record ChangeResult(Guid? Id, List<Guid> CancelledAppointmentIds);
}
