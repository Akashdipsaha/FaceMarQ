using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace FaceMarq.Platform;

public sealed record Attachment(string Name, byte[] Content);

public sealed class Mail(Settings settings)
{
    public bool Ready => settings.Text("mail.host") != "" && settings.Text("mail.from") != "";

    public async Task Send(IEnumerable<string> to, string subject, string text, params Attachment[] files)
    {
        if (!Ready) throw new Problem("No mail server is set up yet. Add one under Setup, Settings, E-mail.");
        var body = new BodyBuilder { TextBody = text };
        foreach (var f in files) body.Attachments.Add(f.Name, f.Content);
        var message = new MimeMessage { Subject = subject, Body = body.ToMessageBody() };
        var from = MailboxAddress.Parse(settings.Text("mail.from"));
        message.From.Add(from);
        message.MessageId = MimeKit.Utils.MimeUtils.GenerateMessageId(from.Domain); // otherwise it names this computer
        message.To.AddRange(to.Select(MailboxAddress.Parse));
        using var smtp = new SmtpClient { Timeout = 20_000 };
        await smtp.ConnectAsync(settings.Text("mail.host"), settings.Int("mail.port"), SecureSocketOptions.Auto);
        if (settings.Text("mail.user") is { Length: > 0 } user)
        {
            if (!smtp.IsSecure) throw new Problem("The mail server offers no encryption, so the password was not sent. Check the port: usually 587, or 465.", status: 409);
            await smtp.AuthenticateAsync(user, settings.Text("mail.password"));
        }
        await smtp.SendAsync(new SendRequest(message));
        try { await smtp.DisconnectAsync(true); }
        catch (Exception e) when (e is IOException or ProtocolException or CommandException or System.Net.Sockets.SocketException) { } // the mail has already been accepted
    }
}
