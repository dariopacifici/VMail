using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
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
    public const string SnoozeFolderName = "Posticipati";

    /// <summary>Gmail refuses messages whose attachments exceed 25 MB.</summary>
    public const long MaxAttachmentsBytes = 25L * 1024 * 1024;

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

                result.Add(new MailFolderInfo(folder.FullName, GetDisplayName(folder, kind), count, unread, kind,
                    folder.DirectorySeparator == '\0' ? '/' : folder.DirectorySeparator));
            }

            // "Posticipati" is VMail's own label: create it up front so the folder is always there,
            // not only after the first snooze.
            if (result.All(f => f.Kind != MailFolderKind.Snoozed))
            {
                try
                {
                    var snoozed = await GetOrCreateSnoozeFolderAsync(client, ct);
                    result.Add(new MailFolderInfo(snoozed.FullName, GetDisplayName(snoozed, MailFolderKind.Snoozed), 0, 0,
                        MailFolderKind.Snoozed,
                        snoozed.DirectorySeparator == '\0' ? '/' : snoozed.DirectorySeparator));
                }
                catch (Exception exception) when (exception is ImapCommandException or InvalidOperationException)
                {
                    // Without the label snoozing will report the error when used.
                }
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
                MessageSummaryItems.PreviewText |
                MessageSummaryItems.BodyStructure,
                ct);

            return summaries
                .Select(summary => new MailMessageSummary(
                    summary.UniqueId,
                    string.IsNullOrWhiteSpace(summary.Envelope?.Subject) ? "(Senza oggetto)" : summary.Envelope.Subject,
                    FormatSender(summary.Envelope?.From.Mailboxes.FirstOrDefault()),
                    summary.InternalDate ?? summary.Envelope?.Date ?? DateTimeOffset.MinValue,
                    (summary.PreviewText ?? string.Empty).Trim(),
                    !summary.Flags.HasValue || !summary.Flags.Value.HasFlag(MessageFlags.Seen),
                    summary.Envelope?.MessageId,
                    HasAttachments(summary)))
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
                message.TextBody ?? HtmlToText(message.HtmlBody),
                ExtractAttachments(message));
        }, cancellationToken);
    }

    public async Task SendAsync(
        AccountSettings account,
        string password,
        OutgoingMessage outgoing,
        CancellationToken cancellationToken = default)
    {
        ValidateAccount(account);

        var message = BuildMessage(account, outgoing);

        using var client = new SmtpClient { Timeout = TimeoutMs };
        await client.ConnectAsync(account.SmtpHost, account.SmtpPort, SecureSocketOptions.StartTls, cancellationToken);
        await client.AuthenticateAsync(account.UserName, NormalizePassword(password), cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    public Task DeleteMessagesAsync(AccountSettings account, string password, string folderName,
        IList<UniqueId> ids, CancellationToken cancellationToken = default) =>
        WithImapAsync(account, password, async (client, ct) =>
        {
            var folder = await OpenWritableAsync(client, folderName, ct);
            var trash = GetSpecial(client, SpecialFolder.Trash);
            if (trash is null || string.Equals(trash.FullName, folder.FullName, StringComparison.Ordinal))
            {
                // Already in the trash: delete permanently.
                await folder.AddFlagsAsync(ids, MessageFlags.Deleted, true, ct);
                await folder.ExpungeAsync(ids, ct);
            }
            else
            {
                await folder.MoveToAsync(ids, trash, ct);
            }

            return true;
        }, cancellationToken);

    public Task MoveMessagesAsync(AccountSettings account, string password, string folderName,
        IList<UniqueId> ids, string destinationFolder, CancellationToken cancellationToken = default) =>
        WithImapAsync(account, password, async (client, ct) =>
        {
            var folder = await OpenWritableAsync(client, folderName, ct);
            var destination = await client.GetFolderAsync(destinationFolder, ct);
            await folder.MoveToAsync(ids, destination, ct);
            return true;
        }, cancellationToken);

    public Task ArchiveMessagesAsync(AccountSettings account, string password, string folderName,
        IList<UniqueId> ids, CancellationToken cancellationToken = default) =>
        WithImapAsync(account, password, async (client, ct) =>
        {
            var folder = await OpenWritableAsync(client, folderName, ct);
            var all = GetSpecial(client, SpecialFolder.All)
                      ?? throw new InvalidOperationException("Cartella «Tutti i messaggi» non trovata.");
            if (!string.Equals(all.FullName, folder.FullName, StringComparison.Ordinal))
            {
                // On Gmail, moving to All Mail removes the current label (= archive).
                await folder.MoveToAsync(ids, all, ct);
            }

            return true;
        }, cancellationToken);

    public Task SetSeenAsync(AccountSettings account, string password, string folderName,
        IList<UniqueId> ids, bool seen, CancellationToken cancellationToken = default) =>
        WithImapAsync(account, password, async (client, ct) =>
        {
            var folder = await OpenWritableAsync(client, folderName, ct);
            if (seen)
            {
                await folder.AddFlagsAsync(ids, MessageFlags.Seen, true, ct);
            }
            else
            {
                await folder.RemoveFlagsAsync(ids, MessageFlags.Seen, true, ct);
            }

            return true;
        }, cancellationToken);

    public Task CreateFolderAsync(AccountSettings account, string password, string? parentFullName,
        string name, CancellationToken cancellationToken = default) =>
        WithImapAsync(account, password, async (client, ct) =>
        {
            var parent = string.IsNullOrEmpty(parentFullName)
                ? client.GetFolder(client.PersonalNamespaces[0])
                : await client.GetFolderAsync(parentFullName, ct);
            await parent.CreateAsync(ValidateLabelName(name), true, ct);
            return true;
        }, cancellationToken);

    public Task RenameFolderAsync(AccountSettings account, string password, string fullName,
        string? newParentFullName, string newName, CancellationToken cancellationToken = default) =>
        WithImapAsync(account, password, async (client, ct) =>
        {
            var folder = await client.GetFolderAsync(fullName, ct);
            var parent = string.IsNullOrEmpty(newParentFullName)
                ? client.GetFolder(client.PersonalNamespaces[0])
                : await client.GetFolderAsync(newParentFullName, ct);
            if (folder.IsOpen)
            {
                await folder.CloseAsync(false, ct);
            }

            await folder.RenameAsync(parent, ValidateLabelName(newName), ct);
            return true;
        }, cancellationToken);

    public Task DeleteFolderAsync(AccountSettings account, string password, string fullName,
        CancellationToken cancellationToken = default) =>
        WithImapAsync(account, password, async (client, ct) =>
        {
            var folder = await client.GetFolderAsync(fullName, ct);
            if (folder.IsOpen)
            {
                await folder.CloseAsync(false, ct);
            }

            // On Gmail this removes the label only: the messages stay in "All Mail".
            await folder.DeleteAsync(ct);
            return true;
        }, cancellationToken);

    public Task SnoozeAsync(AccountSettings account, string password, string folderName,
        IList<UniqueId> ids, CancellationToken cancellationToken = default) =>
        WithImapAsync(account, password, async (client, ct) =>
        {
            var folder = await OpenWritableAsync(client, folderName, ct);
            var snoozed = await GetOrCreateSnoozeFolderAsync(client, ct);
            await folder.MoveToAsync(ids, snoozed, ct);
            return true;
        }, cancellationToken);

    public Task<IReadOnlyList<string>> UnsnoozeAsync(AccountSettings account, string password,
        IReadOnlyCollection<string> messageIds, CancellationToken cancellationToken = default) =>
        WithImapAsync<IReadOnlyList<string>>(account, password, async (client, ct) =>
        {
            var snoozed = await GetOrCreateSnoozeFolderAsync(client, ct);
            await snoozed.OpenAsync(FolderAccess.ReadWrite, ct);
            var woken = new List<string>();
            var uids = new List<UniqueId>();

            foreach (var messageId in messageIds)
            {
                var found = await snoozed.SearchAsync(SearchQuery.HeaderContains("Message-ID", messageId), ct);
                if (found.Count > 0)
                {
                    uids.AddRange(found);
                }

                // Also forget ids that are no longer in the label (moved manually by the user).
                woken.Add(messageId);
            }

            if (uids.Count > 0)
            {
                await snoozed.RemoveFlagsAsync(uids, MessageFlags.Seen, true, ct);
                await snoozed.MoveToAsync(uids, client.Inbox, ct);
            }

            return woken;
        }, cancellationToken);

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

    private static async Task<IMailFolder> OpenWritableAsync(ImapClient client, string folderName, CancellationToken ct)
    {
        var folder = await client.GetFolderAsync(folderName, ct);
        if (!folder.IsOpen || folder.Access != FolderAccess.ReadWrite)
        {
            await folder.OpenAsync(FolderAccess.ReadWrite, ct);
        }

        return folder;
    }

    private static IMailFolder? GetSpecial(ImapClient client, SpecialFolder special)
    {
        try
        {
            return client.GetFolder(special);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static async Task<IMailFolder> GetOrCreateSnoozeFolderAsync(ImapClient client, CancellationToken ct)
    {
        try
        {
            return await client.GetFolderAsync(SnoozeFolderName, ct);
        }
        catch (FolderNotFoundException)
        {
            var root = client.GetFolder(client.PersonalNamespaces[0]);
            return await root.CreateAsync(SnoozeFolderName, true, ct)
                   ?? throw new InvalidOperationException("Impossibile creare l'etichetta «Posticipati».");
        }
    }

    private static string ValidateLabelName(string name)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("Il nome dell'etichetta non può essere vuoto.");
        }

        if (name.Contains('/'))
        {
            throw new ArgumentException("Usa «Sotto-etichetta di» invece del carattere «/» nel nome.");
        }

        return name;
    }

    /// <summary>Builds the MIME message: plain text body plus any attachments.</summary>
    internal static MimeMessage BuildMessage(AccountSettings account, OutgoingMessage outgoing)
    {
        var recipients = outgoing.To
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (recipients.Length == 0)
        {
            throw new ArgumentException("Indica almeno un destinatario.", nameof(outgoing));
        }

        var attachments = outgoing.Attachments ?? [];
        if (attachments.Sum(a => a.Data.LongLength) > MaxAttachmentsBytes)
        {
            throw new ArgumentException("Gli allegati superano il limite di 25 MB di Gmail.", nameof(outgoing));
        }

        var builder = new BodyBuilder { TextBody = outgoing.Body };
        foreach (var attachment in attachments)
        {
            var contentType = ContentType.TryParse(attachment.ContentType, out var parsed)
                ? parsed
                : new ContentType("application", "octet-stream");
            builder.Attachments.Add(SanitizeFileName(attachment.FileName), attachment.Data, contentType);
        }

        var message = new MimeMessage
        {
            Subject = outgoing.Subject,
            Body = builder.ToMessageBody()
        };
        message.From.Add(new MailboxAddress(account.DisplayName, account.EmailAddress));
        foreach (var recipient in recipients)
        {
            message.To.Add(MailboxAddress.Parse(recipient));
        }

        return message;
    }

    private static bool HasAttachments(IMessageSummary summary)
    {
        try
        {
            return summary.Body is not null && summary.Attachments.Any();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Decodes the files of a message: real attachments, attached e-mails and inline parts that
    /// carry a file name (VMail shows the text body, so inline images would otherwise be lost).
    /// </summary>
    internal static IReadOnlyList<MailAttachment> ExtractAttachments(MimeMessage message)
    {
        var result = new List<MailAttachment>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;

        foreach (var entity in message.BodyParts)
        {
            switch (entity)
            {
                case MessagePart { Message: { } attached } messagePart:
                {
                    using var stream = new MemoryStream();
                    attached.WriteTo(stream);
                    var name = messagePart.ContentDisposition?.FileName
                               ?? (string.IsNullOrWhiteSpace(attached.Subject) ? "messaggio" : attached.Subject) + ".eml";
                    result.Add(new MailAttachment(UniqueName(names, SanitizeFileName(name)), "message/rfc822",
                        stream.ToArray()));
                    break;
                }

                case MimePart part:
                {
                    var hasName = !string.IsNullOrWhiteSpace(part.FileName);
                    if (!part.IsAttachment && (!hasName || part is TextPart))
                    {
                        // Message text (plain/HTML) or an unnamed inline image.
                        continue;
                    }

                    if (part.Content is null)
                    {
                        continue;
                    }

                    using var stream = new MemoryStream();
                    part.Content.DecodeTo(stream);
                    var mimeType = part.ContentType.MimeType;
                    var name = hasName
                        ? part.FileName!
                        : $"allegato-{++index}" + (MimeTypes.TryGetExtension(mimeType, out var extension) ? extension : string.Empty);
                    result.Add(new MailAttachment(UniqueName(names, SanitizeFileName(name)), mimeType, stream.ToArray(),
                        !part.IsAttachment));
                    break;
                }
            }
        }

        // Real attachments first, then inline files (signature logos and the like).
        return result.OrderBy(a => a.IsInline).ToList();
    }

    /// <summary>Keeps only the file name and removes characters that are not valid on any OS.</summary>
    internal static string SanitizeFileName(string? name)
    {
        name = (name ?? string.Empty).Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '|', '?', '*']).ToHashSet();
        var clean = new string(name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray())
            .Trim().TrimEnd('.');
        if (clean.Length > 180)
        {
            var extension = Path.GetExtension(clean);
            clean = clean[..(180 - extension.Length)] + extension;
        }

        return clean.Length == 0 || clean is "." or ".." ? "allegato" : clean;
    }

    internal static string UniqueName(ISet<string> used, string name)
    {
        var candidate = name;
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var i = 2; !used.Add(candidate); i++)
        {
            candidate = $"{stem} ({i}){extension}";
        }

        return candidate;
    }

    private static bool IsConnectionLost(Exception exception) =>
        exception is ServiceNotConnectedException or IOException or ImapProtocolException ||
        exception is System.Net.Sockets.SocketException;

    private static MailFolderKind GetKind(ImapClient client, IMailFolder folder)
    {
        if (string.Equals(folder.FullName, SnoozeFolderName, StringComparison.OrdinalIgnoreCase))
        {
            return MailFolderKind.Snoozed;
        }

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
        MailFolderKind.Snoozed => "Posticipati",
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
