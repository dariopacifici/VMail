using System.Text.Json;

namespace VMail.Services;

public sealed class SnoozedMessage
{
    public string MessageId { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public DateTimeOffset Until { get; set; }
}

public sealed class ScheduledMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string To { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTimeOffset SendAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public string? LastError { get; set; }

    /// <summary>Files queued with the message, copied into the local outbox folder.</summary>
    public List<ScheduledAttachment> Attachments { get; set; } = [];
}

public sealed class ScheduledAttachment
{
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public string Path { get; set; } = string.Empty;
}

/// <summary>Local, per-user state that Gmail cannot store over IMAP.</summary>
public sealed class AppState
{
    public List<string> ExpandedFolders { get; set; } = [];
    public bool FoldersSectionCollapsed { get; set; }
    public bool LabelsSectionCollapsed { get; set; }
    public List<SnoozedMessage> Snoozed { get; set; } = [];
    public List<ScheduledMessage> Scheduled { get; set; } = [];
}

public interface IAppStateStore
{
    AppState Load();
    void Save(AppState state);
}

/// <summary>Stored in state.json in <see cref="AppPaths.ConfigDirectory"/> (mode 600: it contains drafts).</summary>
public sealed class AppStateStore : IAppStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _lock = new();

    public AppStateStore(string? baseDirectory = null)
    {
        FilePath = Path.Combine(AppPaths.GetConfigDirectory(baseDirectory), "state.json");
    }

    public string FilePath { get; }

    public AppState Load()
    {
        lock (_lock)
        {
            try
            {
                return File.Exists(FilePath)
                    ? JsonSerializer.Deserialize<AppState>(File.ReadAllText(FilePath)) ?? new AppState()
                    : new AppState();
            }
            catch (JsonException)
            {
                return new AppState();
            }
        }
    }

    public void Save(AppState state)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
            AppPaths.MakePrivate(temporary);

            File.Move(temporary, FilePath, true);
        }
    }
}
