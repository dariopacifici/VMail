using System.Text;
using MimeKit;
using VMail.Models;
using VMail.Services;
using VMail.ViewModels;
using Xunit;

namespace VMail.Tests;

public sealed class AttachmentTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "vmail-att-" + Guid.NewGuid().ToString("N"));

    private static readonly AccountSettings Account = new()
    {
        DisplayName = "Mario Rossi",
        EmailAddress = "mario@gmail.com",
        UserName = "mario@gmail.com",
        ImapHost = "imap.gmail.com",
        SmtpHost = "smtp.gmail.com"
    };

    public AttachmentTests() => Directory.CreateDirectory(_directory);

    private static MimeMessage BuildIncoming()
    {
        var builder = new BodyBuilder
        {
            TextBody = "Ciao, ti allego i file.",
            HtmlBody = "<p>Ciao, ti allego i file.</p><img src=\"cid:logo\">"
        };
        builder.Attachments.Add("fattura.pdf", Encoding.ASCII.GetBytes("%PDF-1.7 finto"), new ContentType("application", "pdf"));
        builder.Attachments.Add("fattura.pdf", Encoding.ASCII.GetBytes("seconda"), new ContentType("application", "pdf"));
        var logo = builder.LinkedResources.Add("logo.png", [137, 80, 78, 71], new ContentType("image", "png"));
        logo.ContentId = "logo";
        var nameless = new MimePart("image", "gif") { Content = new MimeContent(new MemoryStream([71, 73, 70])), ContentId = "x" };
        builder.LinkedResources.Add(nameless);

        var attached = new MimeMessage { Subject = "Messaggio originale", Body = new TextPart("plain") { Text = "Testo" } };
        attached.From.Add(new MailboxAddress("Luigi", "luigi@example.test"));
        builder.Attachments.Add(new MessagePart { Message = attached });

        var message = new MimeMessage { Subject = "Documenti", Body = builder.ToMessageBody() };
        message.From.Add(new MailboxAddress("Anna", "anna@example.test"));
        message.To.Add(new MailboxAddress("Mario", "mario@gmail.com"));
        return message;
    }

    [Fact]
    public void ExtractsAttachmentsInlineFilesAndAttachedMessages()
    {
        var attachments = MailService.ExtractAttachments(BuildIncoming());

        // Real attachments first, inline files (logo) last; unnamed inline images are skipped.
        Assert.Equal(["fattura.pdf", "fattura (2).pdf", "Messaggio originale.eml", "logo.png"],
            attachments.Select(a => a.FileName));
        Assert.Equal("%PDF-1.7 finto", Encoding.ASCII.GetString(attachments[0].Data));
        Assert.Equal("application/pdf", attachments[0].ContentType);
        Assert.False(attachments[0].IsInline);
        Assert.True(attachments[3].IsInline);
        Assert.Equal("message/rfc822", attachments[2].ContentType);
        Assert.Contains("Messaggio originale", Encoding.UTF8.GetString(attachments[2].Data));
    }

    [Fact]
    public void PlainMessageHasNoAttachments()
    {
        var message = new MimeMessage { Body = new TextPart("plain") { Text = "Solo testo" } };
        Assert.Empty(MailService.ExtractAttachments(message));
    }

    [Fact]
    public void OutgoingAttachmentsSurviveARoundTrip()
    {
        var outgoing = new OutgoingMessage("anna@example.test, luigi@example.test", "Foto", "Eccole",
            [new OutgoingAttachment("mare.jpg", "image/jpeg", [1, 2, 3, 4]), new OutgoingAttachment("note.txt", "text/plain", Encoding.UTF8.GetBytes("ciao"))]);

        var message = MailService.BuildMessage(Account, outgoing);
        using var stream = new MemoryStream();
        message.WriteTo(stream, TestContext.Current.CancellationToken);
        stream.Position = 0;
        var parsed = MimeMessage.Load(stream, TestContext.Current.CancellationToken);

        Assert.Equal("Eccole", parsed.TextBody!.Trim());
        Assert.Equal(2, parsed.To.Count);
        var received = MailService.ExtractAttachments(parsed);
        Assert.Equal(["mare.jpg", "note.txt"], received.Select(a => a.FileName));
        Assert.Equal([1, 2, 3, 4], received[0].Data);
        Assert.Equal("ciao", Encoding.UTF8.GetString(received[1].Data));
    }

    [Fact]
    public void RejectsAttachmentsOverGmailLimit()
    {
        var big = new OutgoingAttachment("video.mp4", "video/mp4", new byte[MailService.MaxAttachmentsBytes + 1]);
        Assert.Throws<ArgumentException>(() =>
            MailService.BuildMessage(Account, new OutgoingMessage("a@example.test", "x", "y", [big])));
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Windows\\evil.txt", "evil.txt")]
    [InlineData("a<b>c:d|e?.pdf", "a_b_c_d_e_.pdf")]
    [InlineData("  ", "allegato")]
    [InlineData("..", "allegato")]
    [InlineData("report.", "report")]
    public void SanitizesFileNames(string input, string expected) =>
        Assert.Equal(expected, MailService.SanitizeFileName(input));

    [Theory]
    [InlineData("setup.exe", true)]
    [InlineData("script.SH", true)]
    [InlineData("fattura.pdf.exe", true)]
    [InlineData("trap.exe.", true)]
    [InlineData("fattura.pdf", false)]
    [InlineData("foto.jpg", false)]
    public void FlagsExecutableAttachments(string name, bool dangerous) =>
        Assert.Equal(dangerous, MailAttachment.IsDangerousFileName(name));

    [Fact]
    public async Task SaveAllNeverOverwritesExistingFiles()
    {
        await File.WriteAllTextAsync(Path.Combine(_directory, "fattura.pdf"), "vecchio", TestContext.Current.CancellationToken);
        var attachments = new[]
        {
            new MailAttachment("fattura.pdf", "application/pdf", [1]),
            new MailAttachment("fattura.pdf", "application/pdf", [2])
        };

        var paths = await MainWindowViewModel.SaveAttachmentsToFolderAsync(attachments, _directory);

        Assert.Equal(["fattura (2).pdf", "fattura (3).pdf"], paths.Select(Path.GetFileName));
        Assert.Equal("vecchio", await File.ReadAllTextAsync(Path.Combine(_directory, "fattura.pdf"), TestContext.Current.CancellationToken));
        Assert.Equal([2], await File.ReadAllBytesAsync(paths[1], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void OutboxKeepsScheduledAttachmentsUntilDeleted()
    {
        var outbox = new Outbox(Path.Combine(_directory, "outbox"));
        var item = new ScheduledMessage();
        item.Attachments = outbox.Save(item.Id, [new OutgoingAttachment("a.txt", "text/plain", [7, 8])]);

        var loaded = Outbox.Load(item);
        Assert.Equal("a.txt", Assert.Single(loaded).FileName);
        Assert.Equal([7, 8], loaded[0].Data);

        outbox.Delete(item.Id);
        Assert.Throws<FileNotFoundException>(() => Outbox.Load(item));
    }

    [Fact]
    public void FormatsSizes()
    {
        Assert.Equal("512 B", MailAttachment.FormatSize(512));
        Assert.EndsWith("KB", MailAttachment.FormatSize(20_000));
        Assert.EndsWith("MB", MailAttachment.FormatSize(3_500_000));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }
}
