using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using VMail.Models;

namespace VMail.Services;

/// <summary>
/// Gmail access over IMAP/SMTP. A single authenticated IMAP connection is kept open and
/// reused across operations (serialised by a semaphore), so opening a message does not
/// require a new TLS handshake and login every time.
/// </summary>
public sealed partial class MailService : IMailService, IAsyncDisposable
{
    private const int TimeoutMs = 30_000;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private ImapClient? _imap;
    private string? _imapKey;

    public async Task VerifyAsync(
        AccountSettings account,
        string password,
        CancellationToken cancellationToken = default)
    {
        ValidateAccount(account);
        await WithImapAsync(account, password, (_, _) => Task.FromResult(true), cancellationToken, forceReconnect: true);
    }

    public Task<IReadOnlyList<MailFolderInfo>> GetFoldersAsync(
        AccountSettings account,
        string password,
        CancellationToken cancellationToken = default)
    {
        ValidateAccount(account);
        return WithImapAsync<IReadOnlyList<MailFolderInfo>>(account, password, async (client, ct) =>
        {
            var folders = await client.GetFoldersAsync(client.PersonalNamespaces[0], cancellationToken: ct);
            var result = new List<MailFolderInfo>();

            foreach (var folder in folders)
            {
                // Gmail exposes a "[Gmail]" container that cannot be selected: opening it
                // used to abort the whole connection.
                if (folder.Attributes.HasFlag(FolderAttributes.NoSelect) ||
                    folder.Attributes.HasFlag(FolderAttributes.NonExistent))
                {
                    continue;
                }

                var kind = GetKind(client, folder);
                int count = 0, unread = 0;
                try
                {
                    await folder.StatusAsync(StatusItems.Count | StatusItems.Unread, ct);
                    count = folder.Count;
                    unread = folder.Unread;
                }
                catch (ImapCommandException)
                {
                    // Keep the folder, just without counters.
                }

                result.Add(new MailFolderInfo(folder.FullName, GetDisplayName(folder, kind), count, unread, kind));
            }

            return result
                .OrderBy(f => f.Kind)
                .ThenBy(f => f.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }, cancellationToken);
    }

    public Task<IReadOnlyList<MailMessageSummary>> GetMessagesAsync(
        AccountSettings account,
        string password,
        string folderName,
        int limit,
        CancellationToken cancellationToken = default)
    {
        ValidateAccount(account);
        return WithImapAsync<IReadOnlyList<MailMessageSummary>>(account, password, async (client, ct) =>
        {
            var folder = await client.GetFolderAsync(folderName, ct);
            await folder.OpenAsync(FolderAccess.ReadOnly, ct);

            if (folder.Count == 0)
            {
                return [];
            }

            var first = Math.Max(0, folder.Count - Math.Max(1, limit));
            var summaries = await folder.FetchAsync(
                first,
                folder.Count - 1,
                MessageSummaryItems.UniqueId |
                MessageSummaryItems.Envelope |
                MessageSummaryItems.InternalDate |
                MessageSummaryItems.Flags |
                MessageSummaryItems.PreviewText,
                ct);

            return summaries
                .Select(summary => new MailMessageSummary(
                    summary.UniqueId,
                    string.IsNullOrWhiteSpace(summary.Envelope?.Subject) ? "(Senza oggetto)" : summary.Envelope.Subject,
                    FormatSender(summary.Envelope?.From.Mailboxes.FirstOrDefault()),
                    summary.InternalDate ?? summary.Envelope?.Date ?? DateTimeOffset.MinValue,
                    (summary.PreviewText ?? string.Empty).Trim(),
                    !summary.Flags.HasValue || !summary.Flags.Value.HasFlag(MessageFlags.Seen)))
                .OrderByDescending(m => m.Date)
                .ToList();
        }, cancellationToken);
    }

    public Task<MailMessageContent> GetMessageAsync(
        AccountSettings account,
        string password,
        string folderName,
        UniqueId id,
        CancellationToken cancellationToken = default)
    {
        ValidateAccount(account);
        return WithImapAsync(account, password, async (client, ct) =>
        {
            var folder = await client.GetFolderAsync(folderName, ct);
            if (!folder.IsOpen)
            {
                await folder.OpenAsync(FolderAccess.ReadOnly, ct);
            }

            var message = await folder.GetMessageAsync(id, ct);
            return new MailMessageContent(
                id,
                string.IsNullOrWhiteSpace(message.Subject) ? "(Senza oggetto)" : message.Subject,
                message.From.ToString(),
                message.To.ToString(),
                message.Date,
                message.TextBody ?? HtmlToText(message.HtmlBody));
        }, cancellationToken);
    }

    public async Task SendAsync(
        AccountSettings account,
        string password,
        OutgoingMessage outgoing,
        CancellationToken cancellationToken = default)
    {
        ValidateAccount(account);

        var recipients = outgoing.To
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (recipients.Length == 0)
        {
            throw new ArgumentException("Indica almeno un destinatario.", nameof(outgoing));
        }

        var message = new MimeMessage
        {
            Subject = outgoing.Subject,
            Body = new TextPart("plain") { Text = outgoing.Body }
        };
        message.From.Add(new MailboxAddress(account.DisplayName, account.EmailAddress));

        foreach (var recipient in recipients)
        {
            message.To.Add(MailboxAddress.Parse(recipient));
        }

        using var client = new SmtpClient { Timeout = TimeoutMs };
        await client.ConnectAsync(account.SmtpHost, account.SmtpPort, SecureSocketOptions.StartTls, cancellationToken);
        await client.AuthenticateAsync(account.UserName, NormalizePassword(password), cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    public async Task DisconnectAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await DropClientAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _gate.Dispose();
    }

    private async Task<T> WithImapAsync<T>(
        AccountSettings account,
        string password,
        Func<ImapClient, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken,
        bool forceReconnect = false)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var key = account.UserName + "\n" + NormalizePassword(password);
            if (forceReconnect || _imapKey != key)
            {
                await DropClientAsync();
            }

            try
            {
                var client = await EnsureClientAsync(account, password, key, cancellationToken);
                return await operation(client, cancellationToken);
            }
            catch (Exception exception) when (IsConnectionLost(exception))
            {
                // Gmail drops idle connections: reconnect once and retry.
                await DropClientAsync();
                var client = await EnsureClientAsync(account, password, key, cancellationToken);
                return await operation(client, cancellationToken);
            }
        }
        catch
        {
            if (_imap is { IsAuthenticated: false })
            {
                await DropClientAsync();
            }

            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ImapClient> EnsureClientAsync(
        AccountSettings account,
        string password,
        string key,
        CancellationToken cancellationToken)
    {
        if (_imap is { IsConnected: true, IsAuthenticated: true })
        {
            return _imap;
        }

        await DropClientAsync();
        var client = new ImapClient { Timeout = TimeoutMs };
        try
        {
            await client.ConnectAsync(account.ImapHost, account.ImapPort, SecureSocketOptions.SslOnConnect, cancellationToken);
            await client.AuthenticateAsync(account.UserName, NormalizePassword(password), cancellationToken);
        }
        catch
        {
            client.Dispose();
            throw;
        }

        _imap = client;
        _imapKey = key;
        return client;
    }

    private async Task DropClientAsync()
    {
        var client = _imap;
        _imap = null;
        _imapKey = null;
        if (client is null)
        {
            return;
        }

        try
        {
            if (client.IsConnected)
            {
                using var cts = new CancellationTokenSource(3_000);
                await client.DisconnectAsync(true, cts.Token);
            }
        }
        catch
        {
            // Best effort.
        }
        finally
        {
            client.Dispose();
        }
    }

    private static bool IsConnectionLost(Exception exception) =>
        exception is ServiceNotConnectedException or IOException or ImapProtocolException ||
        exception is System.Net.Sockets.SocketException;

    private static MailFolderKind GetKind(ImapClient client, IMailFolder folder)
    {
        if (folder == client.Inbox || string.Equals(folder.FullName, "INBOX", StringComparison.OrdinalIgnoreCase))
        {
            return MailFolderKind.Inbox;
        }

        var a = folder.Attributes;
        if (a.HasFlag(FolderAttributes.Flagged)) return MailFolderKind.Starred;
        if (a.HasFlag(FolderAttributes.Important)) return MailFolderKind.Important;
        if (a.HasFlag(FolderAttributes.Sent)) return MailFolderKind.Sent;
        if (a.HasFlag(FolderAttributes.Drafts)) return MailFolderKind.Drafts;
        if (a.HasFlag(FolderAttributes.All)) return MailFolderKind.All;
        if (a.HasFlag(FolderAttributes.Junk)) return MailFolderKind.Junk;
        if (a.HasFlag(FolderAttributes.Trash)) return MailFolderKind.Trash;
        return MailFolderKind.Label;
    }

    private static string GetDisplayName(IMailFolder folder, MailFolderKind kind) => kind switch
    {
        MailFolderKind.Inbox => "Posta in arrivo",
        MailFolderKind.Starred => "Speciali",
        MailFolderKind.Important => "Importanti",
        MailFolderKind.Sent => "Inviati",
        MailFolderKind.Drafts => "Bozze",
        MailFolderKind.All => "Tutti i messaggi",
        MailFolderKind.Junk => "Spam",
        MailFolderKind.Trash => "Cestino",
        _ => folder.FullName.StartsWith("[Gmail]", StringComparison.Ordinal) ? folder.Name : folder.FullName.Replace(folder.DirectorySeparator, '/')
    };

    private static string FormatSender(MailboxAddress? mailbox)
    {
        if (mailbox is null)
        {
            return "(Mittente sconosciuto)";
        }

        return string.IsNullOrWhiteSpace(mailbox.Name) ? mailbox.Address : $"{mailbox.Name} <{mailbox.Address}>";
    }

    private static void ValidateAccount(AccountSettings account)
    {
        if (string.IsNullOrWhiteSpace(account.EmailAddress))
        {
            throw new ArgumentException("L'indirizzo email è obbligatorio.", nameof(account));
        }

        if (!account.EmailAddress.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) &&
            !account.EmailAddress.EndsWith("@googlemail.com", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("VMail supporta attualmente solo account @gmail.com.", nameof(account));
        }

        if (!string.Equals(account.ImapHost, "imap.gmail.com", StringComparison.OrdinalIgnoreCase) ||
            account.ImapPort != 993 ||
            !string.Equals(account.SmtpHost, "smtp.gmail.com", StringComparison.OrdinalIgnoreCase) ||
            account.SmtpPort != 587)
        {
            throw new ArgumentException("La configurazione dei server Gmail non è valida.", nameof(account));
        }

        if (!string.Equals(account.UserName, account.EmailAddress, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Il nome utente deve corrispondere all'indirizzo Gmail.", nameof(account));
        }
    }

    /// <summary>Google app passwords are shown as "abcd efgh ijkl mnop": spaces are not part of it.</summary>
    internal static string NormalizePassword(string password) =>
        string.Concat(password.Where(character => !char.IsWhiteSpace(character)));

    internal static string HtmlToText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var text = InvisibleBlocks().Replace(html, string.Empty);
        text = LineBreaks().Replace(text, Environment.NewLine);
        text = Tags().Replace(text, string.Empty);
        text = System.Net.WebUtility.HtmlDecode(text);
        text = ExtraBlankLines().Replace(text, Environment.NewLine + Environment.NewLine);
        return text.Trim();
    }

    [GeneratedRegex(@"<(head|style|script|title)[^>]*>.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex InvisibleBlocks();

    [GeneratedRegex(@"<(br|/p|/div|/tr|/h[1-6]|/li)\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreaks();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"(\s*\r?\n){3,}")]
    private static partial Regex ExtraBlankLines();
}
