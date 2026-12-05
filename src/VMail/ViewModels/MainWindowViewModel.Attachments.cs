using System.Collections.ObjectModel;
using MimeKit;
using VMail.Models;
using VMail.Services;

namespace VMail.ViewModels;

/// <summary>Where a "Salva con nome" picker wants the file written.</summary>
public sealed record SaveTarget(Stream Stream, string? LocalPath);

/// <summary>File dialogs, implemented by the window (they need the platform storage provider).</summary>
public interface IFileDialogs
{
    /// <summary>Lets the user choose files to attach: returns their local paths.</summary>
    Task<IReadOnlyList<string>> PickFilesAsync();

    /// <summary>"Salva con nome": null when cancelled.</summary>
    Task<SaveTarget?> SaveFileAsync(string suggestedName);

    /// <summary>Folder for "Salva tutti": null when cancelled.</summary>
    Task<string?> PickFolderAsync();
}

/// <summary>Attachments: reading (open, save, save all), composing (add, remove, drag and drop) and forwarding.</summary>
public sealed partial class MainWindowViewModel
{
    private Outbox? _outbox;

    public IFileDialogs? FileDialogs { get; set; }

    /// <summary>Files attached to the message being composed.</summary>
    public ObservableCollection<MailAttachment> OutgoingAttachments { get; } = [];

    public AsyncRelayCommand AddAttachmentCommand { get; private set; } = null!;
    public RelayCommand<MailAttachment> RemoveAttachmentCommand { get; private set; } = null!;
    public RelayCommand<MailAttachment> OpenAttachmentCommand { get; private set; } = null!;
    public RelayCommand<MailAttachment> SaveAttachmentCommand { get; private set; } = null!;
    public AsyncRelayCommand SaveAllAttachmentsCommand { get; private set; } = null!;
    public AsyncRelayCommand ForwardCommand { get; private set; } = null!;

    public bool HasOutgoingAttachments => OutgoingAttachments.Count > 0;
    private long OutgoingAttachmentsBytes => OutgoingAttachments.Sum(a => a.Size);
    public bool IsOutgoingOverLimit => OutgoingAttachmentsBytes > MailService.MaxAttachmentsBytes;

    public string OutgoingAttachmentsSummary =>
        (OutgoingAttachments.Count == 1 ? "1 allegato" : $"{OutgoingAttachments.Count} allegati") +
        $" · {MailAttachment.FormatSize(OutgoingAttachmentsBytes)}" +
        (IsOutgoingOverLimit ? " — supera il limite di 25 MB di Gmail" : string.Empty);

    public string ComposeTitle { get => _composeTitle; private set => SetProperty(ref _composeTitle, value); }
    private string _composeTitle = "Nuovo messaggio";

    private Outbox Outbox => _outbox ??= new Outbox(Path.Combine(
        Path.GetDirectoryName((_stateStore as AppStateStore)?.FilePath) ?? AppPaths.ConfigDirectory, "outbox"));

    private void InitializeAttachments()
    {
        AddAttachmentCommand = new AsyncRelayCommand(AddAttachmentAsync, () => FileDialogs is not null);
        RemoveAttachmentCommand = new RelayCommand<MailAttachment>(attachment =>
        {
            if (attachment is not null)
            {
                OutgoingAttachments.Remove(attachment);
            }

            return Task.CompletedTask;
        });
        OpenAttachmentCommand = new RelayCommand<MailAttachment>(OpenAttachmentAsync);
        SaveAttachmentCommand = new RelayCommand<MailAttachment>(SaveAttachmentAsync, _ => FileDialogs is not null);
        SaveAllAttachmentsCommand = new AsyncRelayCommand(SaveAllAttachmentsAsync,
            () => FileDialogs is not null && _currentMessage is { HasAttachments: true });
        ForwardCommand = new AsyncRelayCommand(ForwardAsync, () => IsConnected && _currentMessage is not null && !IsScheduledView);

        OutgoingAttachments.CollectionChanged += (_, _) =>
        {
            RaisePropertyChanged(nameof(HasOutgoingAttachments));
            RaisePropertyChanged(nameof(OutgoingAttachmentsSummary));
            RaisePropertyChanged(nameof(IsOutgoingOverLimit));
        };
    }

    private void NotifyAttachmentCommands()
    {
        AddAttachmentCommand?.RaiseCanExecuteChanged();
        SaveAttachmentCommand?.RaiseCanExecuteChanged();
        SaveAllAttachmentsCommand?.RaiseCanExecuteChanged();
        ForwardCommand?.RaiseCanExecuteChanged();
    }

    // ───────────── Composizione ─────────────

    private async Task AddAttachmentAsync()
    {
        if (FileDialogs is null)
        {
            return;
        }

        try
        {
            await AddAttachmentFilesAsync(await FileDialogs.PickFilesAsync());
        }
        catch (Exception exception)
        {
            Status = $"Impossibile aggiungere l'allegato: {exception.Message}";
        }
    }

    /// <summary>Attaches local files (from the picker or dropped on the compose window).</summary>
    public async Task AddAttachmentFilesAsync(IEnumerable<string> paths)
    {
        var added = 0;
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                Status = $"«{Path.GetFileName(path)}» è una cartella: comprimila in un archivio per allegarla.";
                continue;
            }

            var info = new FileInfo(path);
            if (!info.Exists)
            {
                continue;
            }

            if (OutgoingAttachmentsBytes + info.Length > MailService.MaxAttachmentsBytes)
            {
                Status = $"«{info.Name}» non aggiunto: gli allegati supererebbero il limite di 25 MB di Gmail. " +
                         "Per file grandi condividi un link (es. Google Drive).";
                continue;
            }

            var data = await File.ReadAllBytesAsync(path);
            OutgoingAttachments.Add(new MailAttachment(info.Name, MimeTypes.GetMimeType(info.Name), data));
            added++;
        }

        if (added > 0)
        {
            Status = added == 1 ? "Allegato aggiunto." : $"{added} allegati aggiunti.";
        }
    }

    private IReadOnlyList<OutgoingAttachment> BuildOutgoingAttachments() =>
        OutgoingAttachments.Select(a => new OutgoingAttachment(a.FileName, a.ContentType, a.Data)).ToList();

    private void ResetCompose(string title)
    {
        ComposeTitle = title;
        OutgoingAttachments.Clear();
    }

    private Task ForwardAsync()
    {
        if (_currentMessage is not { } message)
        {
            return Task.CompletedTask;
        }

        ResetCompose("Inoltra");
        OutgoingTo = string.Empty;
        OutgoingSubject = message.Subject.StartsWith("Fwd:", StringComparison.OrdinalIgnoreCase) ||
                          message.Subject.StartsWith("I:", StringComparison.OrdinalIgnoreCase)
            ? message.Subject
            : "Fwd: " + message.Subject;
        var nl = Environment.NewLine;
        OutgoingBody =
            $"{nl}{nl}---------- Messaggio inoltrato ----------{nl}" +
            $"Da: {message.From}{nl}" +
            $"Data: {message.Date.ToLocalTime():dddd d MMMM yyyy, HH:mm}{nl}" +
            $"Oggetto: {message.Subject}{nl}" +
            $"A: {message.To}{nl}{nl}{message.Body}";
        foreach (var attachment in message.Attachments)
        {
            OutgoingAttachments.Add(attachment);
        }

        IsComposing = true;
        return Task.CompletedTask;
    }

    // ───────────── Lettura ─────────────

    private async Task OpenAttachmentAsync(MailAttachment? attachment)
    {
        if (attachment is null)
        {
            return;
        }

        if (attachment.IsPotentiallyDangerous)
        {
            Status = $"Per sicurezza VMail non apre «{attachment.FileName}» (potrebbe eseguire programmi): " +
                     "salvalo e aprilo solo se ti fidi del mittente.";
            await SaveAttachmentAsync(attachment);
            return;
        }

        try
        {
            var folder = Path.Combine(AppPaths.TempAttachmentsDirectory, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            AppPaths.MakePrivate(AppPaths.TempAttachmentsDirectory, directory: true);
            AppPaths.MakePrivate(folder, directory: true);
            var path = Path.Combine(folder, MailService.SanitizeFileName(attachment.FileName));
            await File.WriteAllBytesAsync(path, attachment.Data);
            PlatformLauncher.Open(path);
            Status = $"«{attachment.FileName}» aperto con l'applicazione predefinita.";
        }
        catch (Exception exception)
        {
            Status = $"Impossibile aprire «{attachment.FileName}»: {exception.Message}";
        }
    }

    private async Task SaveAttachmentAsync(MailAttachment? attachment)
    {
        if (attachment is null || FileDialogs is null)
        {
            return;
        }

        try
        {
            var target = await FileDialogs.SaveFileAsync(MailService.SanitizeFileName(attachment.FileName));
            if (target is null)
            {
                return;
            }

            await using (target.Stream)
            {
                await target.Stream.WriteAsync(attachment.Data);
            }

            Status = target.LocalPath is null
                ? $"«{attachment.FileName}» salvato."
                : $"«{attachment.FileName}» salvato in {target.LocalPath}.";
        }
        catch (Exception exception)
        {
            Status = $"Impossibile salvare «{attachment.FileName}»: {exception.Message}";
        }
    }

    private async Task SaveAllAttachmentsAsync()
    {
        if (_currentMessage is not { HasAttachments: true } message || FileDialogs is null)
        {
            return;
        }

        try
        {
            var folder = await FileDialogs.PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            var saved = await SaveAttachmentsToFolderAsync(message.Attachments, folder);
            Status = $"{saved.Count} allegati salvati in {folder}.";
        }
        catch (Exception exception)
        {
            Status = $"Impossibile salvare gli allegati: {exception.Message}";
        }
    }

    /// <summary>Writes the files into a folder without overwriting existing ones ("nome (2).pdf").</summary>
    internal static async Task<IReadOnlyList<string>> SaveAttachmentsToFolderAsync(
        IEnumerable<MailAttachment> attachments, string folder)
    {
        var used = new HashSet<string>(
            Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>(),
            StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        foreach (var attachment in attachments)
        {
            var path = Path.Combine(folder, MailService.UniqueName(used, MailService.SanitizeFileName(attachment.FileName)));
            await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
                await stream.WriteAsync(attachment.Data);
            }

            paths.Add(path);
        }

        return paths;
    }

    // ───────────── Invii programmati ─────────────

    private List<ScheduledAttachment> SaveScheduledAttachments(Guid id) =>
        OutgoingAttachments.Count == 0 ? [] : Outbox.Save(id, BuildOutgoingAttachments());

    private static IReadOnlyList<MailAttachment> LoadScheduledAttachments(ScheduledMessage item)
    {
        try
        {
            return Outbox.Load(item).Select(a => new MailAttachment(a.FileName, a.ContentType, a.Data)).ToList();
        }
        catch
        {
            return [];
        }
    }
}
