using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Berber.Api.Domain;
using Berber.Api.Jobs;
using Berber.IntegrationTests.Auth;
using Microsoft.EntityFrameworkCore;
using static Berber.IntegrationTests.TestData;

namespace Berber.IntegrationTests.Notifications;

[Collection("api")]
public sealed class BackgroundJobTests(ApiFactory factory)
{
    private static readonly DateTimeOffset LongAgo = DateTimeOffset.UtcNow.AddDays(-10);

    // ---- outbox delivery ----

    [Fact]
    public async Task Due_messages_are_sent_and_marked()
    {
        var message = await AddMessageAsync("ali@example.com");

        await factory.RunJobAsync<OutboxDispatchJob>();

        Assert.True(RecordingChannel.Sent.ContainsKey(message.Id));
        var saved = await FindAsync(message.Id);
        Assert.NotNull(saved.SentUtc);
        Assert.Equal(1, saved.Attempts);
    }

    [Fact]
    public async Task Messages_due_later_are_not_sent_yet()
    {
        var message = await AddMessageAsync("later@example.com", due: DateTimeOffset.UtcNow.AddHours(1));

        await factory.RunJobAsync<OutboxDispatchJob>();

        Assert.False(RecordingChannel.Sent.ContainsKey(message.Id));
        Assert.Null((await FindAsync(message.Id)).SentUtc);
    }

    [Fact]
    public async Task Failed_send_is_retried_later_with_the_error_kept()
    {
        var message = await AddMessageAsync("fail-once@example.com");

        await factory.RunJobAsync<OutboxDispatchJob>();

        var saved = await FindAsync(message.Id);
        Assert.Null(saved.SentUtc);
        Assert.Equal(1, saved.Attempts);
        Assert.Contains("Simulated provider outage", saved.LastError);
        Assert.True(saved.DueUtc > DateTimeOffset.UtcNow, "next attempt should be scheduled in the future");
    }

    [Fact]
    public async Task Message_is_given_up_after_the_last_attempt()
    {
        var message = await AddMessageAsync("fail-always@example.com", attempts: OutboxDispatchJob.MaxAttempts - 1);

        await factory.RunJobAsync<OutboxDispatchJob>();
        await MakeDueAsync(message.Id);
        await factory.RunJobAsync<OutboxDispatchJob>();

        var saved = await FindAsync(message.Id);
        Assert.Equal(OutboxDispatchJob.MaxAttempts, saved.Attempts); // not tried again
        Assert.Null(saved.SentUtc);
    }

    [Fact]
    public async Task Unknown_channel_fails_without_stopping_other_messages()
    {
        var broken = await AddMessageAsync("x@example.com", channel: "fax");
        var fine = await AddMessageAsync("y@example.com");

        await factory.RunJobAsync<OutboxDispatchJob>();

        Assert.Contains("fax", (await FindAsync(broken.Id)).LastError);
        Assert.NotNull((await FindAsync(fine.Id)).SentUtc);
    }

    // ---- reminders ----

    [Fact]
    public async Task Reminder_24h_is_queued_once()
    {
        var appointment = await SeedAsync(DateTimeOffset.UtcNow.AddHours(23), createdUtc: LongAgo);

        await factory.RunJobAsync<ReminderJob>();
        await factory.RunJobAsync<ReminderJob>();

        Assert.Equal(2, await CountAsync(appointment.Id, NotificationKind.Reminder24h)); // email + sms, once
        Assert.Equal(0, await CountAsync(appointment.Id, NotificationKind.Reminder2h));
    }

    [Fact]
    public async Task Reminder_2h_is_queued_close_to_the_appointment()
    {
        var appointment = await SeedAsync(DateTimeOffset.UtcNow.AddMinutes(90), createdUtc: LongAgo);

        await factory.RunJobAsync<ReminderJob>();

        Assert.Equal(2, await CountAsync(appointment.Id, NotificationKind.Reminder2h));
        Assert.Equal(0, await CountAsync(appointment.Id, NotificationKind.Reminder24h));
    }

    [Fact]
    public async Task No_24h_reminder_for_a_booking_made_inside_that_window()
    {
        // Booked an hour ago for tomorrow: the confirmation is fresh, a "see you tomorrow" now is noise.
        var appointment = await SeedAsync(DateTimeOffset.UtcNow.AddHours(20), createdUtc: DateTimeOffset.UtcNow.AddHours(-1));

        await factory.RunJobAsync<ReminderJob>();

        Assert.Equal(0, await CountAsync(appointment.Id, NotificationKind.Reminder24h));
    }

    [Fact]
    public async Task No_reminder_for_cancelled_appointments()
    {
        var appointment = await SeedAsync(DateTimeOffset.UtcNow.AddHours(23), createdUtc: LongAgo);
        await using (var db = factory.CreateDbContext())
        {
            await db.Appointments.Where(a => a.Id == appointment.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, AppointmentStatus.CancelledByCustomer));
        }

        await factory.RunJobAsync<ReminderJob>();

        Assert.Equal(0, await CountAsync(appointment.Id, NotificationKind.Reminder24h));
    }

    [Fact]
    public async Task Rescheduling_allows_reminders_for_the_new_time()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var token = $"tok{Guid.NewGuid():N}";
        var appointment = await SeedAppointmentAsync(factory, barber.Id, service.Id,
            DateTimeOffset.UtcNow.AddHours(23), manageToken: token, createdUtc: LongAgo);
        await factory.RunJobAsync<ReminderJob>();

        var moved = await factory.CreateClient().PostAsJsonAsync($"/api/manage/{token}/reschedule", new { startUtc = At("10:00") });

        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        await using var db = factory.CreateDbContext();
        Assert.False(await db.ReminderLogs.AnyAsync(r => r.AppointmentId == appointment.Id));
    }

    // ---- retention (KVKK) ----

    [Fact]
    public async Task Old_appointments_are_anonymized_and_recent_ones_kept()
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        var old = await SeedAppointmentAsync(factory, barber.Id, service.Id, DateTimeOffset.UtcNow.AddMonths(-13));
        var recent = await SeedAppointmentAsync(factory, barber.Id, service.Id, DateTimeOffset.UtcNow.AddMonths(-11));
        var oldMessage = await AddMessageAsync(old.CustomerPhone, channel: "sms", appointmentId: old.Id,
            sentUtc: DateTimeOffset.UtcNow.AddMonths(-13));

        await factory.RunJobAsync<RetentionJob>();

        await using var db = factory.CreateDbContext();
        var oldSaved = await db.Appointments.SingleAsync(a => a.Id == old.Id);
        Assert.NotNull(oldSaved.AnonymizedUtc);
        Assert.Equal("", oldSaved.CustomerPhone);
        Assert.Null((await db.Appointments.SingleAsync(a => a.Id == recent.Id)).AnonymizedUtc);
        Assert.False(await db.OutboxMessages.AnyAsync(m => m.Id == oldMessage.Id));
    }

    // ---- message log in the panel ----

    [Fact]
    public async Task Owner_sees_message_log_with_delivery_status()
    {
        var failed = await AddMessageAsync("fail-log@example.com", attempts: OutboxDispatchJob.MaxAttempts);
        var owner = await PanelClient.OwnerAsync(factory);
        var (barber, _) = await PanelClient.NewBarberAsync(factory);

        var log = await owner.Http.GetFromJsonAsync<List<JsonElement>>("/api/panel/messages?status=Failed");

        var row = Assert.Single(log!, m => m.GetProperty("id").GetGuid() == failed.Id);
        Assert.Equal("Failed", row.GetProperty("status").GetString());
        Assert.All(log!, m => Assert.Equal("Failed", m.GetProperty("status").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await barber.Http.GetAsync("/api/panel/messages")).StatusCode);
    }

    // ---- helpers ----

    private async Task<Appointment> SeedAsync(DateTimeOffset start, DateTimeOffset createdUtc)
    {
        var service = await SeedServiceAsync(factory);
        var barber = await SeedBarberAsync(factory, [service.Id]);
        return await SeedAppointmentAsync(factory, barber.Id, service.Id, start, createdUtc: createdUtc);
    }

    private async Task<OutboxMessage> AddMessageAsync(string to, string channel = "email", DateTimeOffset? due = null,
        int attempts = 0, Guid? appointmentId = null, DateTimeOffset? sentUtc = null)
    {
        await using var db = factory.CreateDbContext();
        var message = new OutboxMessage
        {
            Id = Guid.NewGuid(), Channel = channel, To = to, Subject = "Test", Body = "Merhaba",
            Kind = NotificationKind.Confirmation, AppointmentId = appointmentId,
            DueUtc = due ?? DateTimeOffset.UtcNow.AddSeconds(-1), Attempts = attempts, SentUtc = sentUtc,
        };
        db.OutboxMessages.Add(message);
        await db.SaveChangesAsync();
        return message;
    }

    private async Task MakeDueAsync(Guid id)
    {
        await using var db = factory.CreateDbContext();
        await db.OutboxMessages.Where(m => m.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.DueUtc, DateTimeOffset.UtcNow.AddSeconds(-1)));
    }

    private async Task<OutboxMessage> FindAsync(Guid id)
    {
        await using var db = factory.CreateDbContext();
        return await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == id);
    }

    private async Task<int> CountAsync(Guid appointmentId, NotificationKind kind)
    {
        await using var db = factory.CreateDbContext();
        return await db.OutboxMessages.CountAsync(m => m.AppointmentId == appointmentId && m.Kind == kind);
    }
}
