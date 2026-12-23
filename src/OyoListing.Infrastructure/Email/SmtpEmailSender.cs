using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace OyoListing.Infrastructure.Email;

public sealed class SmtpEmailSender : IEmailSender
{
    private readonly SmtpEmailOptions _options;

    public SmtpEmailSender(IOptions<SmtpEmailOptions> options)
    {
        _options = options.Value;
    }

    public async Task SendAsync(
        string to,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Host) ||
            string.IsNullOrWhiteSpace(_options.FromEmail))
        {
            throw new InvalidOperationException("SMTP email settings are incomplete.");
        }

        using var message = new MailMessage
        {
            From = new MailAddress(_options.FromEmail, _options.FromName),
            Subject = subject,
            Body = htmlBody,
            IsBodyHtml = true
        };

        message.To.Add(new MailAddress(to));

        using var client = new SmtpClient(_options.Host, _options.Port)
{
    EnableSsl = _options.EnableSsl,
    DeliveryMethod = SmtpDeliveryMethod.Network,
    UseDefaultCredentials = false
};

if (!string.IsNullOrWhiteSpace(_options.Username))
{
    client.Credentials = new NetworkCredential(
        _options.Username,
        _options.Password);
}

        cancellationToken.ThrowIfCancellationRequested();
        await client.SendMailAsync(message);
    }
}
