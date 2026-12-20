using System.Globalization;
using Berber.Api.Domain;

namespace Berber.Api.Notifications;

/// <summary>Everything a customer message about one appointment needs.</summary>
public sealed record AppointmentMessageContext(
    Appointment Appointment,
    string ShopName,
    string? ShopPhone,
    string BarberName,
    string ServiceName,
    string ManageUrl,
    TimeZoneInfo Zone,
    string? ShopAddress = null);

/// <summary>
/// Builds the outbox rows for appointment events. Delivery happens later (background dispatcher),
/// which is why these are plain rows saved in the same transaction as the appointment change.
/// </summary>
public static class BookingMessages
{
    public const string Email = "email";
    public const string Sms = "sms";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static IEnumerable<OutboxMessage> Confirmation(AppointmentMessageContext c, DateTimeOffset nowUtc)
    {
        var when = FormatLocal(c.Appointment.StartUtc, c.Zone);
        return Both(c, NotificationKind.Confirmation, nowUtc,
            subject: $"Randevunuz onaylandı – {when}",
            emailBody: $"""
                Merhaba {c.Appointment.CustomerName},

                {c.ShopName} randevunuz oluşturuldu.

                Hizmet: {c.ServiceName}
                Berber: {c.BarberName}
                Tarih:  {when}

                Randevunuzu iptal etmek veya saatini değiştirmek için:
                {c.ManageUrl}

                Görüşmek üzere!
                """,
            sms: $"{c.ShopName}: {when} randevunuz onaylandı ({c.ServiceName}, {c.BarberName}). İptal/değişiklik: {c.ManageUrl}");
    }

    public static IEnumerable<OutboxMessage> Rescheduled(AppointmentMessageContext c, DateTimeOffset nowUtc)
    {
        var when = FormatLocal(c.Appointment.StartUtc, c.Zone);
        return Both(c, NotificationKind.Rescheduled, nowUtc,
            subject: $"Randevunuz değişti – {when}",
            emailBody: $"""
                Merhaba {c.Appointment.CustomerName},

                {c.ShopName} randevunuzun saati değiştirildi.

                Yeni tarih: {when}
                Hizmet:     {c.ServiceName}
                Berber:     {c.BarberName}

                Randevunuzu yönetmek için:
                {c.ManageUrl}
                """,
            sms: $"{c.ShopName}: Randevunuz {when} olarak güncellendi ({c.BarberName}). Yönet: {c.ManageUrl}");
    }

    public static IEnumerable<OutboxMessage> CancelledByCustomer(AppointmentMessageContext c, DateTimeOffset nowUtc)
    {
        var when = FormatLocal(c.Appointment.StartUtc, c.Zone);
        return Both(c, NotificationKind.CancelledByCustomer, nowUtc,
            subject: $"Randevunuz iptal edildi – {when}",
            emailBody: $"""
                Merhaba {c.Appointment.CustomerName},

                {when} tarihli {c.ShopName} randevunuz isteğiniz üzerine iptal edildi.

                Yeni bir randevu almak isterseniz sizi bekleriz.
                """,
            sms: $"{c.ShopName}: {when} randevunuz iptal edildi.");
    }

    public static IEnumerable<OutboxMessage> CancelledByShop(AppointmentMessageContext c, DateTimeOffset nowUtc)
    {
        var when = FormatLocal(c.Appointment.StartUtc, c.Zone);
        var call = string.IsNullOrWhiteSpace(c.ShopPhone) ? "" : $" Bilgi için: {c.ShopPhone}.";
        return Both(c, NotificationKind.CancelledByShop, nowUtc,
            subject: $"Randevunuz dükkân tarafından iptal edildi – {when}",
            emailBody: $"""
                Merhaba {c.Appointment.CustomerName},

                Üzgünüz, {when} tarihli {c.ShopName} randevunuz dükkân tarafından iptal edildi.{call}

                Randevu detayları ve yeni randevu için:
                {c.ManageUrl}
                """,
            sms: $"{c.ShopName}: Üzgünüz, {when} randevunuz dükkân tarafından iptal edildi.{call} Detay: {c.ManageUrl}");
    }

    /// <param name="kind"><see cref="NotificationKind.Reminder24h"/> or <see cref="NotificationKind.Reminder2h"/>.</param>
    public static IEnumerable<OutboxMessage> Reminder(AppointmentMessageContext c, NotificationKind kind, DateTimeOffset nowUtc)
    {
        var when = FormatLocal(c.Appointment.StartUtc, c.Zone);
        var soon = kind == NotificationKind.Reminder2h ? "birazdan" : "yarın";
        var address = c.ShopAddress is null ? "" : $"\nAdres:  {c.ShopAddress}";
        return Both(c, kind, nowUtc,
            subject: $"Hatırlatma: {soon} randevunuz var – {when}",
            emailBody: $"""
                Merhaba {c.Appointment.CustomerName},

                {c.ShopName} randevunuzu hatırlatırız.

                Hizmet: {c.ServiceName}
                Berber: {c.BarberName}
                Tarih:  {when}{address}

                Gelemeyecekseniz lütfen randevunuzu iptal edin, saati başka bir müşterimize verelim:
                {c.ManageUrl}
                """,
            sms: $"{c.ShopName}: Hatırlatma, {when} randevunuz var ({c.BarberName}). Gelemeyecekseniz iptal: {c.ManageUrl}");
    }

    public static string FormatLocal(DateTimeOffset utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(utc, zone).ToString("d MMMM yyyy dddd, HH:mm", Turkish);

    private static IEnumerable<OutboxMessage> Both(
        AppointmentMessageContext c, NotificationKind kind, DateTimeOffset nowUtc,
        string subject, string emailBody, string sms)
    {
        if (!string.IsNullOrWhiteSpace(c.Appointment.CustomerEmail))
        {
            yield return New(c.Appointment, kind, Email, c.Appointment.CustomerEmail, nowUtc, subject, emailBody);
        }

        yield return New(c.Appointment, kind, Sms, c.Appointment.CustomerPhone, nowUtc, subject: null, sms);
    }

    private static OutboxMessage New(
        Appointment appointment, NotificationKind kind, string channel, string to, DateTimeOffset nowUtc,
        string? subject, string body) => new()
    {
        Id = Guid.NewGuid(),
        Channel = channel,
        To = to,
        Subject = subject,
        Body = body,
        Kind = kind,
        AppointmentId = appointment.Id,
        DueUtc = nowUtc,
    };
}
