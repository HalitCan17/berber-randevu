using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Berber.Api.Common;
using Berber.Api.Domain;
using Microsoft.EntityFrameworkCore;
using static Berber.IntegrationTests.TestData;

namespace Berber.IntegrationTests.Booking;

[Collection("api")]
public sealed class BookingApiTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    // ---- catalogue ----

    [Fact]
    public async Task Services_lists_only_active_services_offered_by_an_active_barber()
    {
        var offered = await SeedServiceAsync(factory);
        var inactive = await SeedServiceAsync(factory, active: false);
        var nobodyOffers = await SeedServiceAsync(factory);
        var onlyInactiveBarber = await SeedServiceAsync(factory);
        await SeedBarberAsync(factory, [offered.Id, inactive.Id]);
        await SeedBarberAsync(factory, [onlyInactiveBarber.Id], active: false);

        var services = await _client.GetFromJsonAsync<List<IdOnly>>("/api/public/services");

        var ids = services!.Select(s => s.Id).ToList();
        Assert.Contains(offered.Id, ids);
        Assert.DoesNotContain(inactive.Id, ids);
        Assert.DoesNotContain(nobodyOffers.Id, ids);
        Assert.DoesNotContain(onlyInactiveBarber.Id, ids);
    }

    [Fact]
    public async Task Barbers_lists_active_barbers_offering_the_service()
    {
        var service = await SeedServiceAsync(factory);
        var other = await SeedServiceAsync(factory);
        var offering = await SeedBarberAsync(factory, [service.Id]);
        var inactive = await SeedBarberAsync(factory, [service.Id], active: false);
        var notOffering = await SeedBarberAsync(factory, [other.Id]);

        var barbers = await _client.GetFromJsonAsync<List<IdOnly>>($"/api/public/barbers?serviceId={service.Id}");

        Assert.Equal([offering.Id], barbers!.Select(b => b.Id).ToList());
        Assert.DoesNotContain(inactive.Id, barbers!.Select(b => b.Id));
        Assert.DoesNotContain(notOffering.Id, barbers!.Select(b => b.Id));
    }

    [Fact]
    public async Task Slots_for_any_barber_merge_barbers_and_skip_busy_ones()
    {
        var service = await SeedServiceAsync(factory);
        var a = await SeedBarberAsync(factory, [service.Id]);
        var b = await SeedBarberAsync(factory, [service.Id]);
        await SeedAppointmentAsync(factory, a.Id, service.Id, At("10:00"));

        var slots = await _client.GetFromJsonAsync<List<SlotDto>>(
            $"/api/public/slots?serviceId={service.Id}&barberId=any&date={BookingDay:yyyy-MM-dd}");

        var ten = slots!.Single(s => s.StartUtc == At("10:00"));
        Assert.Equal([b.Id], ten.BarberIds);
        var nine = slots!.Single(s => s.StartUtc == At("09:00"));
        Assert.Equal(new HashSet<Guid> { a.Id, b.Id }, nine.BarberIds.ToHashSet());
    }

    // ---- booking ----

    [Fact]
    public async Task Booking_creates_appointment_and_returns_token()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);

        var response = await BookAsync(service.Id, barber.Id, At("10:00"), phone: "0532 111 22 33");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<BookingResult>();
        Assert.NotNull(body);
        Assert.Equal(barber.DisplayName, body.BarberName);
        Assert.Equal(At("10:00"), body.StartUtc);
        Assert.Equal(At("10:30"), body.EndUtc);

        await using var db = factory.CreateDbContext();
        var saved = await db.Appointments.SingleAsync(a => a.Id == body.Id);
        Assert.Equal(AppointmentStatus.Booked, saved.Status);
        Assert.Equal("+905321112233", saved.CustomerPhone);
        Assert.False(saved.WasAnyBarber);
        Assert.NotEqual(body.ManageToken, saved.ManageTokenHash);          // the token itself is never stored
        Assert.Equal(TokenService.Hash(body.ManageToken), saved.ManageTokenHash);
    }

    [Fact]
    public async Task Booking_same_slot_twice_returns_409()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);

        var first = await BookAsync(service.Id, barber.Id, At("11:00"));
        var second = await BookAsync(service.Id, barber.Id, At("11:15"));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        await AssertProblemAsync(second, HttpStatusCode.Conflict, "slot_taken");
    }

    [Fact]
    public async Task Concurrent_bookings_for_same_slot_only_one_succeeds()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => BookAsync(service.Id, barber.Id, At("12:00"))));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Booking_outside_working_hours_or_off_grid_returns_409()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);

        await AssertProblemAsync(await BookAsync(service.Id, barber.Id, At("20:00")), HttpStatusCode.Conflict, "slot_taken");
        await AssertProblemAsync(await BookAsync(service.Id, barber.Id, At("10:07")), HttpStatusCode.Conflict, "slot_taken");
    }

    [Fact]
    public async Task Third_future_booking_same_phone_returns_422()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var phone = RandomPhone();
        var samePhoneOtherFormat = "0" + phone[3..]; // "+90532..." -> "0532..."

        Assert.Equal(HttpStatusCode.Created, (await BookAsync(service.Id, barber.Id, At("09:00"), phone)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await BookAsync(service.Id, barber.Id, At("09:30"), samePhoneOtherFormat)).StatusCode);

        var third = await BookAsync(service.Id, barber.Id, At("10:00"), phone);

        await AssertProblemAsync(third, HttpStatusCode.UnprocessableEntity, "limit_reached");
    }

    [Fact]
    public async Task Cancelled_or_past_bookings_do_not_count_toward_the_limit()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var phone = RandomPhone();
        var past = await SeedAppointmentAsync(factory, barber.Id, service.Id, DateTimeOffset.UtcNow.AddDays(-2), phone: phone);
        var cancelled = await SeedAppointmentAsync(factory, barber.Id, service.Id, At("15:00"), phone: phone);
        await using (var db = factory.CreateDbContext())
        {
            await db.Appointments.Where(a => a.Id == cancelled.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, AppointmentStatus.CancelledByCustomer));
        }

        Assert.Equal(HttpStatusCode.Created, (await BookAsync(service.Id, barber.Id, At("09:00"), phone)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await BookAsync(service.Id, barber.Id, At("10:00"), phone)).StatusCode);
        Assert.NotEqual(Guid.Empty, past.Id);
    }

    [Fact]
    public async Task Any_barber_assigns_least_busy_active_barber_offering_service()
    {
        var service = await SeedServiceAsync(factory);
        var other = await SeedServiceAsync(factory);
        var busy = await SeedBarberAsync(factory, [service.Id]);
        var free = await SeedBarberAsync(factory, [service.Id]);
        await SeedBarberAsync(factory, [service.Id], active: false);
        await SeedBarberAsync(factory, [other.Id]);
        await SeedAppointmentAsync(factory, busy.Id, service.Id, At("14:00"));

        var response = await BookAsync(service.Id, barberId: null, At("10:00"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<BookingResult>();
        await using var db = factory.CreateDbContext();
        var saved = await db.Appointments.SingleAsync(a => a.Id == body!.Id);
        Assert.Equal(free.Id, saved.BarberId);
        Assert.True(saved.WasAnyBarber);
    }

    [Fact]
    public async Task Any_barber_with_nobody_free_returns_409()
    {
        var service = await SeedServiceAsync(factory);
        var only = await SeedBarberAsync(factory, [service.Id]);
        await SeedAppointmentAsync(factory, only.Id, service.Id, At("16:00"));

        await AssertProblemAsync(await BookAsync(service.Id, null, At("16:00")), HttpStatusCode.Conflict, "slot_taken");
    }

    [Theory]
    [InlineData(false, "ali@example.com", "0532 123 45 67", "Ali Kaya", "kvkkConsent")]
    [InlineData(true, "", "0532 123 45 67", "Ali Kaya", "email")]
    [InlineData(true, "not-an-email", "0532 123 45 67", "Ali Kaya", "email")]
    [InlineData(true, "ali@example.com", "12345", "Ali Kaya", "phone")]
    [InlineData(true, "ali@example.com", "0532 123 45 67", " ", "name")]
    public async Task Invalid_input_returns_400_with_field_error(
        bool consent, string email, string phone, string name, string field)
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);

        var response = await _client.PostAsJsonAsync("/api/public/appointments", new
        {
            serviceId = service.Id, barberId = barber.Id, startUtc = At("10:00"),
            name, phone, email, kvkkConsent = consent,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Unknown_service_or_barber_not_offering_it_returns_400()
    {
        var service = await SeedServiceAsync(factory);
        var other = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [other.Id]);

        Assert.Equal(HttpStatusCode.BadRequest, (await BookAsync(Guid.NewGuid(), barber.Id, At("10:00"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await BookAsync(service.Id, barber.Id, At("10:00"))).StatusCode);
    }

    [Fact]
    public async Task Booking_writes_confirmation_to_outbox_in_same_transaction()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);

        var ok = await BookAsync(service.Id, barber.Id, At("13:00"));
        var rejected = await BookAsync(service.Id, barber.Id, At("13:00"));

        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        var body = await ok.Content.ReadFromJsonAsync<BookingResult>();
        await using var db = factory.CreateDbContext();
        var messages = await db.OutboxMessages.Where(m => m.AppointmentId == body!.Id).ToListAsync();
        Assert.Contains(messages, m => m.Channel == "email" && m.Kind == NotificationKind.Confirmation);
        Assert.Contains(messages, m => m.Channel == "sms" && m.Kind == NotificationKind.Confirmation);
        Assert.All(messages, m => Assert.Contains(body!.ManageToken, m.Body)); // the manage link is in the message
        Assert.Equal(2, messages.Count); // the rejected attempt left nothing behind
    }

    // ---- helpers ----

    private Task<HttpResponseMessage> BookAsync(Guid serviceId, Guid? barberId, DateTimeOffset startUtc, string? phone = null) =>
        _client.PostAsJsonAsync("/api/public/appointments", new
        {
            serviceId,
            barberId,
            startUtc,
            name = "Ali Kaya",
            phone = phone ?? RandomPhone(),
            email = "ali@example.com",
            kvkkConsent = true,
        });

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
    }

    private sealed record IdOnly(Guid Id);
    private sealed record SlotDto(DateTimeOffset StartUtc, List<Guid> BarberIds);
    private sealed record BookingResult(
        Guid Id, string ManageToken, DateTimeOffset StartUtc, DateTimeOffset EndUtc, string BarberName, string ServiceName);
}
