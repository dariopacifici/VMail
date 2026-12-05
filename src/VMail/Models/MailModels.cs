using System.ComponentModel;
using Avalonia.Media;
using MailKit;

namespace VMail.Models;

public sealed record AccountSettings
{
    public string DisplayName { get; init; } = string.Empty;
    public string EmailAddress { get; init; } = string.Empty;
    public string ImapHost { get; init; } = string.Empty;
    public int ImapPort { get; init; } = 993;
    public bool ImapUseSsl { get; init; } = true;
    public string SmtpHost { get; init; } = string.Empty;
    public int SmtpPort { get; init; } = 587;
    public bool SmtpUseSsl { get; init; }
    public string UserName { get; init; } = string.Empty;
}

public enum MailFolderKind
{
    Inbox,
    Starred,
    Snoozed,
    Important,
    Scheduled,
    Sent,
    Drafts,
    All,
    Junk,
    Trash,
    Label
}

public sealed record MailFolderInfo(
    string FullName,
    string DisplayName,
    int MessageCount,
    int UnreadCount = 0,
    MailFolderKind Kind = MailFolderKind.Label,
    char Separator = '/')
{
    public bool IsSystem => Kind != MailFolderKind.Label;

    private static readonly Dictionary<MailFolderKind, Geometry> Icons = new();

    public bool HasUnread => UnreadCount > 0;

    public Geometry Icon
    {
        get
        {
            lock (Icons)
            {
                if (!Icons.TryGetValue(Kind, out var geometry))
                {
                    geometry = Geometry.Parse(IconData);
                    Icons[Kind] = geometry;
                }

                return geometry;
            }
        }
    }

    /// <summary>Icon path data (24×24 Material-style glyph) for the folder kind.</summary>
    public string IconData => Kind switch
    {
        MailFolderKind.Inbox => "M19 3H5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2V5a2 2 0 0 0-2-2zm0 12h-4a3 3 0 0 1-6 0H5V5h14v10z",
        MailFolderKind.Starred => "M12 17.27 18.18 21l-1.64-7.03L22 9.24l-7.19-.61L12 2 9.19 8.63 2 9.24l5.46 4.73L5.82 21z",
        MailFolderKind.Important => "M3.5 18.99 11 19c.65 0 1.26-.31 1.63-.84L17 12l-4.37-6.16C12.26 5.31 11.65 5 11 5l-7.5.01L8.34 12 3.5 18.99z",
        MailFolderKind.Sent => "M2.01 21 23 12 2.01 3 2 10l15 2-15 2z",
        MailFolderKind.Drafts => "M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM20.71 7.04a1 1 0 0 0 0-1.41l-2.34-2.34a1 1 0 0 0-1.41 0l-1.83 1.83 3.75 3.75 1.83-1.83z",
        MailFolderKind.All => "M20 6h-8l-2-2H4a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2zm0 12H4V8h16v10z",
        MailFolderKind.Junk => "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zm1 15h-2v-2h2v2zm0-4h-2V7h2v6z",
        MailFolderKind.Snoozed => "M11.99 2A10 10 0 1 0 12 22a10 10 0 0 0-.01-20zM12 20a8 8 0 1 1 0-16 8 8 0 0 1 0 16zm.5-13H11v6l5.25 3.15.75-1.23-4.5-2.67z",
        MailFolderKind.Scheduled => "M19 4h-1V2h-2v2H8V2H6v2H5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2V6a2 2 0 0 0-2-2zm0 16H5V9h14v11zm-7-9h5v5h-5z",
        MailFolderKind.Trash => "M6 19a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2V7H6v12zM19 4h-3.5l-1-1h-5l-1 1H5v2h14V4z",
        _ => "M17.63 5.84A2 2 0 0 0 16 5L5 5.01A2 2 0 0 0 3 7v10c0 1.1.9 1.99 2 1.99L16 19c.67 0 1.27-.33 1.63-.84L22 12l-4.37-6.16z"
    };
}

public sealed class MailMessageSummary(
    UniqueId id,
    string subject,
    string from,
    DateTimeOffset date,
    string preview,
    bool isUnread,
    string? messageId = null,
    bool hasAttachments = false) : INotifyPropertyChanged
{
    private bool _isUnread = isUnread;
    private string? _note;

    /// <summary>RFC 5322 Message-ID: stable across Gmail label moves (UIDs are not).</summary>
    public string? MessageId { get; } = messageId;

    /// <summary>Extra line shown in the list (e.g. "Posticipato fino a…", "Invio programmato…").</summary>
    public string? Note
    {
        get => _note;
        set
        {
            _note = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Note)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasNote)));
        }
    }

    public bool HasNote => !string.IsNullOrEmpty(_note);

    /// <summary>True when the message carries at least one attachment (paperclip in the list).</summary>
    public bool HasAttachments { get; } = hasAttachments;

    public event PropertyChangedEventHandler? PropertyChanged;

    public UniqueId Id { get; } = id;
    public string Subject { get; } = subject;
    public string From { get; } = from;
    public DateTimeOffset Date { get; } = date;
    public string Preview { get; } = preview;

    public bool IsUnread
    {
        get => _isUnread;
        set
        {
            if (_isUnread == value)
            {
                return;
            }

            _isUnread = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsUnread)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TitleWeight)));
        }
    }

    public string SenderName
    {
        get
        {
            var name = From;
            var angle = name.IndexOf('<');
            if (angle > 0)
            {
                name = name[..angle];
            }

            name = name.Trim().Trim('"').Trim();
            return string.IsNullOrEmpty(name) ? From : name;
        }
    }

    public string SenderInitial =>
        SenderName.FirstOrDefault(char.IsLetterOrDigit) is var c && c != default
            ? char.ToUpperInvariant(c).ToString()
            : "?";

    private static readonly string[] Palette =
    [
        "#e74c3c", "#e67e22", "#f1c40f", "#27ae60", "#16a085",
        "#1d99f3", "#3f51b5", "#9b59b6", "#e91e63", "#795548"
    ];

    public IBrush AvatarBrush
    {
        get
        {
            var hash = 0;
            foreach (var c in SenderName.ToLowerInvariant())
            {
                hash = unchecked(hash * 31 + c);
            }

            return Brush.Parse(Palette[(int)((uint)hash % Palette.Length)]);
        }
    }

    public FontWeight TitleWeight => IsUnread ? FontWeight.Bold : FontWeight.Normal;

    public string DateLabel
    {
        get
        {
            var local = Date.ToLocalTime();
            var today = DateTime.Today;
            if (local.Date == today)
            {
                return local.ToString("HH:mm");
            }

            return local.Year == today.Year ? local.ToString("d MMM") : local.ToString("dd/MM/yy");
        }
    }
}

public sealed record MailMessageContent(
    UniqueId Id,
    string Subject,
    string From,
    string To,
    DateTimeOffset Date,
    string Body,
    IReadOnlyList<MailAttachment> Attachments)
{
    public bool HasAttachments => Attachments.Count > 0;

    public string AttachmentsSummary => Attachments.Count == 1
        ? "1 allegato · " + MailAttachment.FormatSize(Attachments[0].Size)
        : $"{Attachments.Count} allegati · {MailAttachment.FormatSize(Attachments.Sum(a => a.Size))}";
}

/// <summary>A file received with a message (or queued with a scheduled one), already decoded.</summary>
public sealed class MailAttachment(string fileName, string contentType, byte[] data, bool isInline = false)
{
    public string FileName { get; } = fileName;
    public string ContentType { get; } = contentType;
    public byte[] Data { get; } = data;
    public bool IsInline { get; } = isInline;
    public long Size => Data.LongLength;
    public string SizeLabel => FormatSize(Size);

    public string Extension
    {
        get
        {
            var extension = Path.GetExtension(FileName).TrimStart('.').ToUpperInvariant();
            return extension.Length is > 0 and <= 4 ? extension : "FILE";
        }
    }

    public IBrush KindBrush => Brush.Parse(Path.GetExtension(FileName).ToLowerInvariant() switch
    {
        ".pdf" => "#da4453",
        ".doc" or ".docx" or ".odt" or ".rtf" or ".txt" or ".md" => "#1d99f3",
        ".xls" or ".xlsx" or ".ods" or ".csv" => "#27ae60",
        ".ppt" or ".pptx" or ".odp" or ".key" => "#f67400",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".xz" => "#7f8c8d",
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".svg" or ".heic" => "#9b59b6",
        ".mp3" or ".wav" or ".ogg" or ".flac" or ".m4a" => "#e91e63",
        ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm" => "#3f51b5",
        ".eml" or ".msg" => "#16a085",
        _ => "#6e7378"
    });

    /// <summary>
    /// Files that would run code when opened with a double click: VMail only lets the user save them.
    /// </summary>
    public bool IsPotentiallyDangerous => IsDangerousFileName(FileName);

    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".scr", ".pif", ".bat", ".cmd", ".msi", ".msp", ".msc", ".cpl", ".hta", ".jar",
        ".js", ".jse", ".vbs", ".vbe", ".wsf", ".wsh", ".ps1", ".psm1", ".lnk", ".reg", ".inf", ".dll",
        ".sh", ".bash", ".zsh", ".csh", ".run", ".bin", ".appimage", ".desktop", ".deb", ".rpm",
        ".app", ".command", ".pkg", ".dmg", ".workflow", ".scpt", ".applescript", ".py", ".pl", ".rb"
    };

    public static bool IsDangerousFileName(string fileName) =>
        DangerousExtensions.Contains(Path.GetExtension(fileName.Trim().TrimEnd('.')));

    public static string FormatSize(long bytes)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        return bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => (bytes / 1024.0).ToString("0", culture) + " KB",
            < 1024L * 1024 * 1024 => (bytes / (1024.0 * 1024)).ToString("0.0", culture) + " MB",
            _ => (bytes / (1024.0 * 1024 * 1024)).ToString("0.00", culture) + " GB"
        };
    }
}

/// <summary>A file attached to an outgoing message.</summary>
public sealed record OutgoingAttachment(string FileName, string ContentType, byte[] Data);

public sealed record OutgoingMessage(
    string To,
    string Subject,
    string Body,
    IReadOnlyList<OutgoingAttachment>? Attachments = null);
