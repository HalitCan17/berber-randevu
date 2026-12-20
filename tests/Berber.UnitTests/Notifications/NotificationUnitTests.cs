using Berber.Api.Domain;
using Berber.Api.Jobs;
using Berber.Api.Notifications;

namespace Berber.UnitTests.Notifications;

public sealed class NotificationUnitTests
{
    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 60)]
    [InlineData(3, 120)]
    [InlineData(4, 240)]
    public void Retry_delay_doubles_after_each_failure(int attempts, int expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), OutboxDispatchJob.RetryDelay(attempts));
    }

    [Fact]
    public void Smtp_message_has_sender_recipient_subject_and_plain_text_body()
    {
        var options = new SmtpOptions { FromAddress = "randevu@berber.test", FromName = "Berber Dükkânı" };
        var outbox = new OutboxMessage
        {
            Id = Guid.NewGuid(), Channel = "email", To = "ali@example.com",
            Subject = "Randevunuz onaylandı", Body = "Merhaba Ali,\nGörüşmek üzere!",
            Kind = NotificationKind.Confirmation,
        };

        using var mail = SmtpEmailChannel.BuildMessage(outbox, options);

        Assert.Equal("randevu@berber.test", mail.From!.Address);
        Assert.Equal("Berber Dükkânı", mail.From.DisplayName);
        Assert.Equal("ali@example.com", Assert.Single(mail.To).Address);
        Assert.Equal("Randevunuz onaylandı", mail.Subject);
        Assert.Contains("Görüşmek üzere!", mail.Body);
        Assert.False(mail.IsBodyHtml);
    }
}
