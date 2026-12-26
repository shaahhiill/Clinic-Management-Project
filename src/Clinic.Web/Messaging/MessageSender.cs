using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Clinic.Web.Messaging;

public enum SendOutcome
{
    /// <summary>The mail server accepted the message.</summary>
    Sent,

    /// <summary>No mail server is configured, so nothing left this machine.</summary>
    NotConfigured,
}

public interface IMessageSender
{
    Task<SendOutcome> SendAsync(string recipient, string subject, string body, CancellationToken ct);
}

public sealed class MailOptions
{
    public string? Host { get; init; }
    public int Port { get; init; } = 587;
    public string? Username { get; init; }
    public string? Password { get; init; }
    public string From { get; init; } = "no-reply@clinic.example";

    /// <summary>Development only: write messages to this folder instead of sending them.</summary>
    public string? PickupDirectory { get; init; }
}

public sealed class MailMessageSender(IOptions<MailOptions> options) : IMessageSender
{
    public async Task<SendOutcome> SendAsync(string recipient, string subject, string body, CancellationToken ct)
    {
        var mail = options.Value;
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(mail.From));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        if (mail.Host is null)
        {
            if (mail.PickupDirectory is { } folder)
            {
                Directory.CreateDirectory(folder);
                await message.WriteToAsync(Path.Combine(folder, $"{Guid.NewGuid():N}.eml"), ct);
            }
            return SendOutcome.NotConfigured;
        }

        using var client = new SmtpClient();
        await client.ConnectAsync(mail.Host, mail.Port, SecureSocketOptions.StartTls, ct);
        if (mail is { Username: { } name, Password: { } password }) await client.AuthenticateAsync(name, password, ct);
        await client.SendAsync(new SmtpSendRequest(message), ct);
        await client.DisconnectAsync(true, ct);
        return SendOutcome.Sent;
    }
}
