using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace MailServiceApi.Mail;

public record SmtpSettings(string Host, int Port, string From);

public class MailSender(SmtpSettings smtp)
{
    public async Task SendAsync(ReservationMailRequest r, CancellationToken ct)
    {
        var (subject, html, text) = ReservationMailTemplate.Build(r);

        var msg = new MimeMessage();
        msg.From.Add(MailboxAddress.Parse(smtp.From));
        msg.To.Add(new MailboxAddress(r.GuestName, r.Email));
        msg.Subject = subject;
        msg.Body = new BodyBuilder { HtmlBody = html, TextBody = text }.ToMessageBody();

        using var client = new SmtpClient();
        // shortcut: TLS/auth yok, sadece Mailpit; gerçek SMTP için Aşama 6'da
        await client.ConnectAsync(smtp.Host, smtp.Port, SecureSocketOptions.None, ct);
        await client.SendAsync(msg, ct);
        await client.DisconnectAsync(true, ct);
    }
}
