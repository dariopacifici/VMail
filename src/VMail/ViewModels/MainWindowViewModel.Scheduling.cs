using System.Globalization;
using Avalonia.Threading;
using MailKit;
using VMail.Models;
using VMail.Services;

namespace VMail.ViewModels;

/// <summary>
/// Snooze and scheduled send. Gmail does not expose either feature over IMAP, so VMail keeps the
/// schedule locally (state.json) and acts on it while it is running (also from the tray).
/// </summary>
public sealed partial class MainWindowViewModel
{
    private enum DateDialogMode { Snooze, Schedule }

    private readonly Dictionary<UniqueId, ScheduledMessage> _scheduledById = [];
    private readonly Dictionary<Guid, DateTimeOffset> _nextSendAttempt = [];
    private DispatcherTimer? _timer;
    private bool _processing;

    private bool _isDateDialogOpen;
    private string _dateDialogTitle = string.Empty;
    private string _dateDialogError = string.Empty;
    private DateTime? _dateDialogDate;
    private TimeSpan? _dateDialogTime;
    private DateDialogMode _dateDialogMode;

    public RelayCommand<string> SnoozeCommand { get; private set; } = null!;
    public RelayCommand<string> ScheduleSendCommand { get; private set; } = null!;
    public AsyncRelayCommand UnsnoozeNowCommand { get; private set; } = null!;
    public AsyncRelayCommand EditScheduledCommand { get; private set; } = null!;
    public AsyncRelayCommand SendScheduledNowCommand { get; private set; } = null!;
    public AsyncRelayCommand ConfirmDateCommand { get; private set; } = null!;
    public AsyncRelayCommand CancelDateCommand { get; private set; } = null!;

    /// <summary>Raised to show a desktop notification (title, body).</summary>
    public event Action<string, string>? NotificationRequested;

    public bool IsDateDialogOpen { get => _isDateDialogOpen; private set => SetProperty(ref _isDateDialogOpen, value); }
    public string DateDialogTitle { get => _dateDialogTitle; private set => SetProperty(ref _dateDialogTitle, value); }
    public DateTime? DateDialogDate { get => _dateDialogDate; set => SetProperty(ref _dateDialogDate, value); }
    public TimeSpan? DateDialogTime { get => _dateDialogTime; set => SetProperty(ref _dateDialogTime, value); }

    public string DateDialogError
    {
        get => _dateDialogError;
        private set
        {
            if (SetProperty(ref _dateDialogError, value))
            {
                RaisePropertyChanged(nameof(HasDateDialogError));
            }
        }
    }

    public bool HasDateDialogError => !string.IsNullOrEmpty(DateDialogError);

    public bool IsSnoozedView => SelectedFolder?.Kind == MailFolderKind.Snoozed;
    public bool HasPendingWork => _state.Snoozed.Count > 0 || _state.Scheduled.Count > 0;

    // Labels shown in the menus, with the actual time (refreshed every minute).
    public string SnoozeLaterLabel => "Più tardi oggi · " + Preset("later").ToString("HH:mm");
    public string SnoozeTomorrowLabel => "Domani · " + Preset("tomorrow").ToString("ddd HH:mm");
    public string SnoozeWeekendLabel => "Questo weekend · " + Preset("weekend").ToString("ddd d MMM, HH:mm");
    public string SnoozeNextWeekLabel => "Settimana prossima · " + Preset("nextweek").ToString("ddd d MMM, HH:mm");
    public string ScheduleTomorrowMorningLabel => "Domani mattina · " + Preset("tomorrow-morning").ToString("ddd d MMM, HH:mm");
    public string ScheduleTomorrowAfternoonLabel => "Domani pomeriggio · " + Preset("tomorrow-afternoon").ToString("ddd d MMM, HH:mm");
    public string ScheduleMondayLabel => "Lunedì mattina · " + Preset("monday").ToString("ddd d MMM, HH:mm");

    private void InitializeScheduling()
    {
        SnoozeCommand = new RelayCommand<string>(SnoozeAsync, _ => CanActOnMail && !IsSnoozedView);
        ScheduleSendCommand = new RelayCommand<string>(ScheduleSendAsync, _ => IsConnected);
        UnsnoozeNowCommand = new AsyncRelayCommand(UnsnoozeNowAsync, () => IsConnected && IsSnoozedView && HasActionTargets);
        EditScheduledCommand = new AsyncRelayCommand(EditScheduledAsync, () => IsScheduledView && HasActionTargets);
        SendScheduledNowCommand = new AsyncRelayCommand(SendScheduledNowAsync, () => IsConnected && IsScheduledView && HasActionTargets && !IsBusy);
        ConfirmDateCommand = new AsyncRelayCommand(ConfirmDateAsync);
        CancelDateCommand = new AsyncRelayCommand(() => { IsDateDialogOpen = false; return Task.CompletedTask; });

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += async (_, _) =>
        {
            RaisePresetLabels();
            await ProcessDueItemsAsync();
        };
        _timer.Start();
    }

    private void RaisePresetLabels()
    {
        foreach (var name in new[]
                 {
                     nameof(SnoozeLaterLabel), nameof(SnoozeTomorrowLabel), nameof(SnoozeWeekendLabel),
                     nameof(SnoozeNextWeekLabel), nameof(ScheduleTomorrowMorningLabel),
                     nameof(ScheduleTomorrowAfternoonLabel), nameof(ScheduleMondayLabel)
                 })
        {
            RaisePropertyChanged(name);
        }
    }

    /// <summary>Gmail-like presets.</summary>
    internal static DateTime Preset(string name, DateTime? now = null)
    {
        var current = now ?? DateTime.Now;
        var today = current.Date;
        DateTime NextDay(DayOfWeek day)
        {
            var days = ((int)day - (int)current.DayOfWeek + 7) % 7;
            return today.AddDays(days == 0 ? 7 : days);
        }

        return name switch
        {
            "later" => current.Hour < 15
                ? today.AddHours(18)
                : current.AddHours(3).AddMinutes(-current.Minute).AddSeconds(-current.Second),
            "tomorrow" or "tomorrow-morning" => today.AddDays(1).AddHours(8),
            "tomorrow-afternoon" => today.AddDays(1).AddHours(13),
            "weekend" => NextDay(DayOfWeek.Saturday).AddHours(8),
            "nextweek" or "monday" => NextDay(DayOfWeek.Monday).AddHours(8),
            _ => current.AddHours(1)
        };
    }

    internal static string FormatWhen(DateTimeOffset when)
    {
        var local = when.ToLocalTime().DateTime;
        var culture = CultureInfo.CurrentCulture;
        if (local.Date == DateTime.Today)
        {
            return "oggi alle " + local.ToString("HH:mm", culture);
        }

        if (local.Date == DateTime.Today.AddDays(1))
        {
            return "domani alle " + local.ToString("HH:mm", culture);
        }

        return local.ToString("dddd d MMMM 'alle' HH:mm", culture);
    }

    // ───────────── Posticipa ─────────────

    private async Task SnoozeAsync(string? preset)
    {
        if (preset == "custom")
        {
            OpenDateDialog(DateDialogMode.Snooze, "Posticipa fino a…", Preset("tomorrow"));
            return;
        }

        await SnoozeUntilAsync(Preset(preset ?? "tomorrow"));
    }

    private async Task SnoozeUntilAsync(DateTimeOffset until)
    {
        var targets = ActionTargets.ToList();
        var missing = targets.Count(m => string.IsNullOrEmpty(m.MessageId));
        if (missing > 0)
        {
            Status = "Alcuni messaggi non hanno un Message-ID e non possono essere posticipati.";
            return;
        }

        var entries = targets.Select(m => new SnoozedMessage
        {
            MessageId = m.MessageId!,
            Subject = m.Subject,
            From = m.SenderName,
            Until = until
        }).ToList();

        // Persist first: if VMail is closed right after the move the message still comes back.
        _state.Snoozed.RemoveAll(s => entries.Any(e => e.MessageId == s.MessageId));
        _state.Snoozed.AddRange(entries);
        SaveState();

        await RunMessageActionAsync(
            "Posticipo in corso…",
            "{0} messaggi posticipati: torneranno in arrivo " + FormatWhen(until) + ".",
            (account, password, folder, ids) => _mailService.SnoozeAsync(account, password, folder, ids));

        if (targets.Any(_allMessages.Contains))
        {
            // The move failed: forget the schedule.
            _state.Snoozed.RemoveAll(s => entries.Contains(s));
            SaveState();
        }
    }

    private async Task UnsnoozeNowAsync()
    {
        var ids = ActionTargets.Select(m => m.MessageId).OfType<string>().ToList();
        if (ids.Count == 0 || !TryGetConnection(out var account, out var password))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var woken = await _mailService.UnsnoozeAsync(account, password, ids);
            _state.Snoozed.RemoveAll(s => woken.Contains(s.MessageId));
            SaveState();
            Status = $"{ids.Count} messaggi riportati in Posta in arrivo.";
        }
        catch (Exception exception)
        {
            Status = $"Operazione non riuscita: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }

        await LoadFoldersAsync(SelectedFolder?.FullName, reloadMessages: true);
    }

    // ───────────── Programma invio ─────────────

    private Task ScheduleSendAsync(string? preset)
    {
        if (!ValidateOutgoing())
        {
            return Task.CompletedTask;
        }

        if (preset == "custom")
        {
            OpenDateDialog(DateDialogMode.Schedule, "Programma l'invio per…", Preset("tomorrow-morning"));
            return Task.CompletedTask;
        }

        ScheduleOutgoing(Preset(preset ?? "tomorrow-morning"));
        return Task.CompletedTask;
    }

    private bool ValidateOutgoing()
    {
        if (string.IsNullOrWhiteSpace(OutgoingTo))
        {
            Status = "Indica almeno un destinatario.";
            return false;
        }

        try
        {
            foreach (var address in OutgoingTo.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                MimeKit.MailboxAddress.Parse(address);
            }
        }
        catch (Exception)
        {
            Status = "Uno degli indirizzi dei destinatari non è valido.";
            return false;
        }

        return true;
    }

    private void ScheduleOutgoing(DateTimeOffset sendAt)
    {
        if (IsOutgoingOverLimit)
        {
            Status = "Gli allegati superano il limite di 25 MB di Gmail: rimuovine qualcuno.";
            return;
        }

        var item = new ScheduledMessage
        {
            To = OutgoingTo.Trim(),
            Subject = OutgoingSubject,
            Body = OutgoingBody,
            SendAt = sendAt
        };

        try
        {
            item.Attachments = SaveScheduledAttachments(item.Id);
        }
        catch (Exception exception)
        {
            Outbox.Delete(item.Id);
            Status = $"Impossibile conservare gli allegati per l'invio programmato: {exception.Message}";
            return;
        }

        _state.Scheduled.Add(item);
        SaveState();
        IsComposing = false;
        OutgoingAttachments.Clear();
        Status = $"Invio programmato per {FormatWhen(sendAt)}. Lo trovi in «Programmati».";
        UpdateScheduledFolder();
    }

    private MailFolderInfo BuildScheduledFolder() =>
        new(ScheduledFolderId, "Programmati", _state.Scheduled.Count, _state.Scheduled.Count, MailFolderKind.Scheduled);

    private void UpdateScheduledFolder()
    {
        var index = SystemFolders.ToList().FindIndex(f => f.Kind == MailFolderKind.Scheduled);
        if (index < 0)
        {
            return;
        }

        var folder = BuildScheduledFolder();
        var wasSelected = SelectedFolder?.Kind == MailFolderKind.Scheduled;
        _suppressFolderLoad = true;
        try
        {
            SystemFolders[index] = folder;
            if (wasSelected)
            {
                _selectedSystemFolder = folder;
                RaisePropertyChanged(nameof(SelectedSystemFolder));
                _selectedFolder = folder;
                RaisePropertyChanged(nameof(SelectedFolder));
                RaisePropertyChanged(nameof(ListTitle));
            }
        }
        finally
        {
            _suppressFolderLoad = false;
        }

        if (wasSelected)
        {
            ShowScheduledMessages();
        }
    }

    private void ShowScheduledMessages()
    {
        _scheduledById.Clear();
        var list = new List<MailMessageSummary>();
        uint id = 1;
        foreach (var item in _state.Scheduled.OrderBy(s => s.SendAt))
        {
            var uid = new UniqueId(id++);
            _scheduledById[uid] = item;
            var preview = item.Body.ReplaceLineEndings(" ").Trim();
            list.Add(new MailMessageSummary(uid,
                string.IsNullOrWhiteSpace(item.Subject) ? "(Senza oggetto)" : item.Subject,
                "A: " + item.To, item.SendAt, preview.Length > 160 ? preview[..160] : preview, false,
                hasAttachments: item.Attachments.Count > 0)
            {
                Note = item.LastError is null
                    ? "Invio programmato " + FormatWhen(item.SendAt)
                    : "Invio non riuscito, nuovo tentativo a breve: " + item.LastError
            });
        }

        _allMessages = list;
        FilterMessages();
        RaisePropertyChanged(nameof(ListSubtitle));
        IsLoadingList = false;
        SelectedMessage = Messages.FirstOrDefault();
        if (SelectedMessage is null)
        {
            CurrentMessage = null;
        }
    }

    private void ShowScheduledMessage(MailMessageSummary summary)
    {
        if (_scheduledById.TryGetValue(summary.Id, out var item))
        {
            CurrentMessage = new MailMessageContent(summary.Id, summary.Subject,
                _account?.EmailAddress ?? string.Empty, item.To, item.SendAt,
                $"Invio programmato {FormatWhen(item.SendAt)}.{Environment.NewLine}{Environment.NewLine}{item.Body}",
                LoadScheduledAttachments(item));
        }
    }

    private IEnumerable<ScheduledMessage> ScheduledTargets() =>
        ActionTargets.Select(m => _scheduledById.GetValueOrDefault(m.Id)).OfType<ScheduledMessage>().ToList();

    private Task CancelScheduledAsync(IEnumerable<MailMessageSummary> targets)
    {
        var items = ScheduledTargets().ToList();
        foreach (var item in items)
        {
            _state.Scheduled.Remove(item);
            Outbox.Delete(item.Id);
        }

        SaveState();
        Status = $"{items.Count} invii programmati annullati.";
        UpdateScheduledFolder();
        return Task.CompletedTask;
    }

    private Task EditScheduledAsync()
    {
        if (ScheduledTargets().FirstOrDefault() is not { } item)
        {
            return Task.CompletedTask;
        }

        var attachments = LoadScheduledAttachments(item);
        _state.Scheduled.Remove(item);
        SaveState();
        UpdateScheduledFolder();
        ResetCompose("Modifica messaggio programmato");
        foreach (var attachment in attachments)
        {
            OutgoingAttachments.Add(attachment);
        }

        Outbox.Delete(item.Id);
        OutgoingTo = item.To;
        OutgoingSubject = item.Subject;
        OutgoingBody = item.Body;
        IsComposing = true;
        Status = "Invio programmato annullato: modifica il messaggio e invialo o riprogrammalo.";
        return Task.CompletedTask;
    }

    private async Task SendScheduledNowAsync()
    {
        foreach (var item in ScheduledTargets())
        {
            item.SendAt = DateTimeOffset.Now;
            _nextSendAttempt.Remove(item.Id);
        }

        SaveState();
        await ProcessDueItemsAsync();
    }

    // ───────────── Data e ora personalizzate ─────────────

    private void OpenDateDialog(DateDialogMode mode, string title, DateTime initial)
    {
        _dateDialogMode = mode;
        DateDialogTitle = title;
        DateDialogDate = initial.Date;
        DateDialogTime = initial.TimeOfDay;
        DateDialogError = string.Empty;
        IsDateDialogOpen = true;
    }

    private async Task ConfirmDateAsync()
    {
        if (DateDialogDate is not { } date || DateDialogTime is not { } time)
        {
            DateDialogError = "Scegli data e ora.";
            return;
        }

        var when = date.Date + time;
        if (when <= DateTime.Now.AddMinutes(1))
        {
            DateDialogError = "Scegli un momento nel futuro.";
            return;
        }

        IsDateDialogOpen = false;
        if (_dateDialogMode == DateDialogMode.Snooze)
        {
            await SnoozeUntilAsync(when);
        }
        else
        {
            ScheduleOutgoing(when);
        }
    }

    // ───────────── Scheduler ─────────────

    /// <summary>Wakes up due snoozed messages and sends due scheduled messages.</summary>
    public async Task ProcessDueItemsAsync()
    {
        if (_processing || !TryGetConnectionQuiet(out var account, out var password))
        {
            return;
        }

        _processing = true;
        try
        {
            var now = DateTimeOffset.Now;
            var changed = false;

            var dueSnoozes = _state.Snoozed.Where(s => s.Until <= now).ToList();
            if (dueSnoozes.Count > 0)
            {
                try
                {
                    var woken = await _mailService.UnsnoozeAsync(account, password, dueSnoozes.Select(s => s.MessageId).ToList());
                    _state.Snoozed.RemoveAll(s => woken.Contains(s.MessageId));
                    changed = true;
                    var first = dueSnoozes[0];
                    NotificationRequested?.Invoke(
                        dueSnoozes.Count == 1 ? "Messaggio di nuovo in arrivo" : $"{dueSnoozes.Count} messaggi di nuovo in arrivo",
                        dueSnoozes.Count == 1 ? $"{first.From}: {first.Subject}" : "I messaggi posticipati sono tornati in Posta in arrivo.");
                    Status = $"{dueSnoozes.Count} messaggi posticipati sono tornati in Posta in arrivo.";
                }
                catch (Exception exception)
                {
                    Status = $"Impossibile riportare i messaggi posticipati: {exception.Message}";
                }
            }

            foreach (var item in _state.Scheduled.Where(s => s.SendAt <= now).ToList())
            {
                if (_nextSendAttempt.TryGetValue(item.Id, out var next) && next > now)
                {
                    continue;
                }

                try
                {
                    await _mailService.SendAsync(account, password,
                        new OutgoingMessage(item.To, item.Subject, item.Body, Outbox.Load(item)));
                    _state.Scheduled.Remove(item);
                    Outbox.Delete(item.Id);
                    _nextSendAttempt.Remove(item.Id);
                    changed = true;
                    NotificationRequested?.Invoke("Messaggio programmato inviato", $"A {item.To}: {item.Subject}");
                    Status = $"Messaggio programmato inviato a {item.To}.";
                }
                catch (Exception exception)
                {
                    item.LastError = exception.Message;
                    _nextSendAttempt[item.Id] = now.AddMinutes(5);
                    changed = true;
                    Status = $"Invio programmato non riuscito (riprovo tra 5 minuti): {exception.Message}";
                }
            }

            if (changed)
            {
                SaveState();
                UpdateScheduledFolder();
                if (dueSnoozes.Count > 0)
                {
                    var reload = SelectedFolder?.Kind is MailFolderKind.Inbox or MailFolderKind.Snoozed;
                    await LoadFoldersAsync(SelectedFolder?.FullName, reloadMessages: reload);
                }
            }
        }
        finally
        {
            _processing = false;
        }
    }

    private bool TryGetConnectionQuiet(out AccountSettings account, out string password)
    {
        account = _account!;
        password = _password ?? string.Empty;
        return _account is not null && _password is not null;
    }

    private void NotifySchedulingCommands()
    {
        SnoozeCommand?.RaiseCanExecuteChanged();
        ScheduleSendCommand?.RaiseCanExecuteChanged();
        UnsnoozeNowCommand?.RaiseCanExecuteChanged();
        EditScheduledCommand?.RaiseCanExecuteChanged();
        SendScheduledNowCommand?.RaiseCanExecuteChanged();
        RaisePropertyChanged(nameof(IsSnoozedView));
        NewLabelCommand?.RaiseCanExecuteChanged();
    }
}
