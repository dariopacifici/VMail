using MailKit;
using VMail.Models;

namespace VMail.ViewModels;

/// <summary>Destination offered by "Sposta in…".</summary>
public sealed record MoveTarget(string FullName, string Display, int Depth);

public sealed partial class MainWindowViewModel
{
    public AsyncRelayCommand DeleteCommand { get; private set; } = null!;
    public AsyncRelayCommand ArchiveCommand { get; private set; } = null!;
    public AsyncRelayCommand MarkReadCommand { get; private set; } = null!;
    public AsyncRelayCommand MarkUnreadCommand { get; private set; } = null!;
    public RelayCommand<string> MoveToCommand { get; private set; } = null!;

    public bool HasActionTargets => ActionTargets.Count > 0;
    private bool CanActOnMail => IsConnected && HasActionTargets && !IsScheduledView;

    private void InitializeActions()
    {
        DeleteCommand = new AsyncRelayCommand(DeleteAsync, () => IsConnected && HasActionTargets);
        ArchiveCommand = new AsyncRelayCommand(ArchiveAsync, () => CanActOnMail && SelectedFolder?.Kind != MailFolderKind.All);
        MarkReadCommand = new AsyncRelayCommand(() => SetSeenAsync(true), () => CanActOnMail);
        MarkUnreadCommand = new AsyncRelayCommand(() => SetSeenAsync(false), () => CanActOnMail);
        MoveToCommand = new RelayCommand<string>(MoveToAsync, _ => CanActOnMail);
    }

    /// <summary>Folders a message can be moved to: Inbox, labels (as a tree), Spam and Trash.</summary>
    public IReadOnlyList<MoveTarget> GetMoveTargets()
    {
        var current = SelectedFolder?.FullName;
        var result = new List<MoveTarget>();

        void Add(MailFolderInfo folder, int depth, string display)
        {
            if (folder.FullName != current)
            {
                result.Add(new MoveTarget(folder.FullName, display, depth));
            }
        }

        foreach (var folder in Folders.Where(f => f.Kind == MailFolderKind.Inbox))
        {
            Add(folder, 0, folder.DisplayName);
        }

        foreach (var node in LabelTree.SelectMany(n => n.SelfAndDescendants()))
        {
            if (node.Folder is { } folder)
            {
                Add(folder, node.Path.Count(c => c == folder.Separator), node.Name);
            }
        }

        foreach (var folder in Folders.Where(f => f.Kind is MailFolderKind.Junk or MailFolderKind.Trash))
        {
            Add(folder, 0, folder.DisplayName);
        }

        return result;
    }

    private async Task DeleteAsync()
    {
        if (IsScheduledView)
        {
            await CancelScheduledAsync(ActionTargets);
            return;
        }

        var inTrash = SelectedFolder?.Kind == MailFolderKind.Trash;
        await RunMessageActionAsync(
            inTrash ? "Eliminazione definitiva…" : "Spostamento nel cestino…",
            inTrash ? "{0} messaggi eliminati definitivamente." : "{0} messaggi spostati nel cestino.",
            (account, password, folder, ids) => _mailService.DeleteMessagesAsync(account, password, folder, ids));
    }

    private Task ArchiveAsync() => RunMessageActionAsync(
        "Archiviazione…",
        "{0} messaggi archiviati.",
        (account, password, folder, ids) => _mailService.ArchiveMessagesAsync(account, password, folder, ids));

    private Task MoveToAsync(string? destination)
    {
        if (string.IsNullOrEmpty(destination))
        {
            return Task.CompletedTask;
        }

        var name = Folders.FirstOrDefault(f => f.FullName == destination)?.DisplayName ?? destination;
        return RunMessageActionAsync(
            $"Spostamento in {name}…",
            "{0} messaggi spostati in " + name + ".",
            (account, password, folder, ids) => _mailService.MoveMessagesAsync(account, password, folder, ids, destination));
    }

    private async Task SetSeenAsync(bool seen)
    {
        if (SelectedFolder is not { } folder || !TryGetConnection(out var account, out var password))
        {
            return;
        }

        var targets = ActionTargets.ToList();
        try
        {
            foreach (var message in targets)
            {
                message.IsUnread = !seen;
            }

            RaisePropertyChanged(nameof(ListSubtitle));
            await _mailService.SetSeenAsync(account, password, folder.FullName, targets.Select(m => m.Id).ToList(), seen);
            Status = seen ? $"{targets.Count} messaggi segnati come letti." : $"{targets.Count} messaggi segnati come non letti.";
            await RefreshCountersAsync();
        }
        catch (Exception exception)
        {
            Status = $"Operazione non riuscita: {exception.Message}";
        }
    }

    /// <summary>
    /// Runs an action that removes messages from the current folder: they disappear from the list
    /// immediately and the next message is selected.
    /// </summary>
    private async Task RunMessageActionAsync(
        string busyText,
        string doneFormat,
        Func<AccountSettings, string, string, IList<UniqueId>, Task> action)
    {
        if (SelectedFolder is not { } folder || !TryGetConnection(out var account, out var password))
        {
            return;
        }

        var targets = ActionTargets.ToList();
        if (targets.Count == 0)
        {
            return;
        }

        var nextIndex = Math.Max(0, Messages.IndexOf(targets[0]));
        IsBusy = true;
        Status = busyText;
        try
        {
            await action(account, password, folder.FullName, targets.Select(m => m.Id).ToList());

            foreach (var message in targets)
            {
                _allMessages.Remove(message);
                Messages.Remove(message);
            }

            _selectedMessages = [];
            RaisePropertyChanged(nameof(ListSubtitle));
            RaisePropertyChanged(nameof(HasMultipleSelection));
            CurrentMessage = null;
            SelectedMessage = Messages.Count == 0 ? null : Messages[Math.Min(nextIndex, Messages.Count - 1)];
            Status = string.Format(doneFormat, targets.Count);
        }
        catch (Exception exception)
        {
            Status = $"Operazione non riuscita: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshCountersAsync();
    }

    private void NotifyActionCommands()
    {
        // Called from the base constructor path before InitializeActions has run.
        DeleteCommand?.RaiseCanExecuteChanged();
        ArchiveCommand?.RaiseCanExecuteChanged();
        MarkReadCommand?.RaiseCanExecuteChanged();
        MarkUnreadCommand?.RaiseCanExecuteChanged();
        MoveToCommand?.RaiseCanExecuteChanged();
        RaisePropertyChanged(nameof(HasActionTargets));
    }
}
