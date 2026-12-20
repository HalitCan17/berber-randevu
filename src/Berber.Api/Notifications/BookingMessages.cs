using System.Globalization;
using Berber.Api.Domain;

namespace Berber.Api.Notifications;

/// <summary>
/// Builds the outbox rows for appointment events. Delivery happens later (background dispatcher),
/// which is why these are plain rows that get saved in the same transaction as the appointment.
/// </summary>
public static class BookingMessages
{
    public const string Email = "email";
    public const string Sms = "sms";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static IEnumerable<OutboxMessage> Confirmation(
        Appointment appointment, string shopName, string barberName, string serviceName,
        string manageUrl, TimeZoneInfo zone, DateTimeOffset nowUtc)
    {
        var when = FormatLocal(appointment.StartUtc, zone);

        yield return New(appointment, Email, appointment.CustomerEmail, nowUtc,
            subject: $"Randevunuz onaylandı – {when}",
            body: $"""
                Merhaba {appointment.CustomerName},

                {shopName} randevunuz oluşturuldu.

                Hizmet: {serviceName}
                Berber: {barberName}
                Tarih:  {when}

                Randevunuzu iptal etmek veya saatini değiştirmek için:
                {manageUrl}

                Görüşmek üzere!
                """);

        yield return New(appointment, Sms, appointment.CustomerPhone, nowUtc,
            subject: null,
            body: $"{shopName}: {when} randevunuz onaylandı ({serviceName}, {barberName}). İptal/değişiklik: {manageUrl}");
    }

    public static string FormatLocal(DateTimeOffset utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(utc, zone).ToString("d MMMM yyyy dddd, HH:mm", Turkish);

    private static OutboxMessage New(
        Appointment appointment, string channel, string to, DateTimeOffset nowUtc, string? subject, string body) => new()
    {
        Id = Guid.NewGuid(),
        Channel = channel,
        To = to,
        Subject = subject,
        Body = body,
        Kind = NotificationKind.Confirmation,
        AppointmentId = appointment.Id,
        DueUtc = nowUtc,
    };
}
