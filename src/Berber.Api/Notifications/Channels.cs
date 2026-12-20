using System.Net;
using System.Net.Mail;
using Berber.Api.Domain;
using Microsoft.Extensions.Options;

namespace Berber.Api.Notifications;

/// <summary>A way to deliver an outbox message (email, SMS...). Throwing means "try again later".</summary>
public interface INotificationChannel
{
    /// <summary>Matches <see cref="OutboxMessage.Channel"/>, e.g. "email" or "sms".</summary>
    string Name { get; }

    Task SendAsync(OutboxMessage message, CancellationToken ct);
}

public sealed class NotificationOptions
{
    public const string Section = "Notifications";

    /// <summary>"Capture" (default: log only, see the panel's message log) or "Smtp" (really send).</summary>
    public string EmailMode { get; set; } = "Capture";

    public int DispatchIntervalSeconds { get; set; } = 15;

    public SmtpOptions Smtp { get; set; } = new();

    public bool SendsRealEmail => string.Equals(EmailMode, "Smtp", StringComparison.OrdinalIgnoreCase);
}

public sealed class SmtpOptions
{
    public string Host { get; set; } = "";

    /// <summary>587 with STARTTLS works for Brevo, Gmail and most providers.</summary>
    public int Port { get; set; } = 587;

    public bool EnableSsl { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "Berber Randevu";
}

/// <summary>
/// Real email over SMTP, using the client built into .NET (no extra packages). It supports STARTTLS
/// on port 587, which is what Brevo and Gmail offer. Swapping in MailKit later only touches this class.
/// </summary>
public sealed class SmtpEmailChannel(IOptions<NotificationOptions> options) : INotificationChannel
{
    public string Name => BookingMessages.Email;

    public async Task SendAsync(OutboxMessage message, CancellationToken ct)
    {
        var smtp = options.Value.Smtp;
        using var mail = BuildMessage(message, smtp);
        using var client = new SmtpClient(smtp.Host, smtp.Port)
        {
            EnableSsl = smtp.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 30_000,
            Credentials = string.IsNullOrEmpty(smtp.Username) ? null : new NetworkCredential(smtp.Username, smtp.Password),
        };
        await client.SendMailAsync(mail, ct);
    }

    public static MailMessage BuildMessage(OutboxMessage message, SmtpOptions smtp) =>
        new(new MailAddress(smtp.FromAddress, smtp.FromName), new MailAddress(message.To))
        {
            Subject = message.Subject ?? "",
            Body = message.Body,
            IsBodyHtml = false,
            BodyEncoding = System.Text.Encoding.UTF8,
            SubjectEncoding = System.Text.Encoding.UTF8,
        };
}

/// <summary>
/// Pretends to deliver: logs the message and lets it count as sent. Used for SMS until a provider is
/// chosen, and for email in development and demo mode. The panel's message log shows what "went out".
/// </summary>
public sealed class CapturingChannel(string name, ILogger<CapturingChannel> logger) : INotificationChannel
{
    public string Name => name;

    public Task SendAsync(OutboxMessage message, CancellationToken ct)
    {
        logger.LogInformation("[{Channel} captured] to {To}: {Subject}", name, message.To, message.Subject ?? message.Body);
        return Task.CompletedTask;
    }
}
