using System.Collections.ObjectModel;
using System.Diagnostics;
using VMail.Models;
using VMail.Services;

namespace VMail.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    public const string AppPasswordsUrl = "https://myaccount.google.com/apppasswords";
    public const string ScheduledFolderId = "vmail:scheduled";

    private readonly ISettingsStore _settingsStore;
    private readonly ICredentialStore _credentialStore;
    private readonly IMailService _mailService;
    private readonly IAppStateStore _stateStore;
    private readonly AppState _state;

    private AccountSettings? _account;
    private string? _password;
    private string _status = "Pronto.";
    private bool _isBusy;
    private bool _isLoadingList;
    private bool _isLoadingMessage;
    private bool _isSettingsOpen = true;
    private bool _isComposing;
    private bool _rememberPassword = true;
    private string _loginError = string.Empty;
    private MailFolderInfo? _selectedFolder;
    private MailFolderInfo? _selectedSystemFolder;
    private FolderNode? _selectedLabelNode;
    private MailMessageSummary? _selectedMessage;
    private IReadOnlyList<MailMessageSummary> _selectedMessages = [];
    private MailMessageContent? _currentMessage;
    private string _displayName = string.Empty;
    private string _emailAddress = string.Empty;
    private string _passwordInput = string.Empty;
    private string _searchText = string.Empty;
    private string _outgoingTo = string.Empty;
    private string _outgoingSubject = string.Empty;
    private string _outgoingBody = string.Empty;
    private List<MailMessageSummary> _allMessages = [];
    private int _listVersion;
    private int _messageVersion;
    private bool _suppressFolderLoad;

    public MainWindowViewModel(
        ISettingsStore settingsStore,
        ICredentialStore credentialStore,
        IMailService mailService,
        IAppStateStore? stateStore = null)
    {
        _settingsStore = settingsStore;
        _credentialStore = credentialStore;
        _mailService = mailService;
        _stateStore = stateStore ?? new AppStateStore();
        _state = _stateStore.Load();

        ConnectCommand = new AsyncRelayCommand(ConnectAsync, () => !IsBusy);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy && IsConnected);
        SendCommand = new AsyncRelayCommand(SendAsync, () => !IsBusy && IsConnected);
        OpenComposeCommand = new AsyncRelayCommand(OpenComposeAsync, () => IsConnected);
        CancelComposeCommand = new AsyncRelayCommand(CancelComposeAsync);
        OpenSettingsCommand = new AsyncRelayCommand(OpenSettingsAsync, () => !IsBusy);
        CloseSettingsCommand = new AsyncRelayCommand(CloseSettingsAsync, () => IsConnected);
        LogoutCommand = new AsyncRelayCommand(LogoutAsync, () => !IsBusy && _account is not null);
        OpenAppPasswordsCommand = new AsyncRelayCommand(OpenAppPasswordsAsync);
        ReplyCommand = new AsyncRelayCommand(ReplyAsync, () => IsConnected && _currentMessage is not null && !IsScheduledView);

        InitializeActions();
        InitializeLabels();
        InitializeScheduling();
        InitializeAttachments();
    }

    /// <summary>Gmail system folders (Inbox, Sent…) plus the local "Scheduled" view.</summary>
    public ObservableCollection<MailFolderInfo> SystemFolders { get; } = [];

    /// <summary>User labels as a collapsible tree.</summary>
    public ObservableCollection<FolderNode> LabelTree { get; } = [];

    /// <summary>All real IMAP folders, flat.</summary>
    public List<MailFolderInfo> Folders { get; } = [];

    public ObservableCollection<MailMessageSummary> Messages { get; } = [];

    public AsyncRelayCommand ConnectCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand SendCommand { get; }
    public AsyncRelayCommand OpenComposeCommand { get; }
    public AsyncRelayCommand CancelComposeCommand { get; }
    public AsyncRelayCommand OpenSettingsCommand { get; }
    public AsyncRelayCommand CloseSettingsCommand { get; }
    public AsyncRelayCommand LogoutCommand { get; }
    public AsyncRelayCommand OpenAppPasswordsCommand { get; }
    public AsyncRelayCommand ReplyCommand { get; }

    public string DisplayName { get => _displayName; set => SetProperty(ref _displayName, value); }
    public string EmailAddress { get => _emailAddress; set => SetProperty(ref _emailAddress, value); }
    public string Password { get => _passwordInput; set => SetProperty(ref _passwordInput, value); }

    public bool RememberPassword { get => _rememberPassword; set => SetProperty(ref _rememberPassword, value); }
    public bool CanRememberPassword => _credentialStore.IsPersistent;
    public string CredentialStoreName => _credentialStore.Name;

    public string RememberHint => _credentialStore.IsPersistent
        ? $"La password viene conservata cifrata in {_credentialStore.Name}: non dovrai reinserirla ai prossimi avvii."
        : "Nessun portachiavi di sistema disponibile: la password resterà solo in memoria fino alla chiusura.";

    public string RememberLabel => _credentialStore.IsPersistent
        ? $"Ricorda la password ({_credentialStore.Name})"
        : "Ricorda la password (portachiavi non disponibile)";

    public string LoginError
    {
        get => _loginError;
        private set
        {
            if (SetProperty(ref _loginError, value))
            {
                RaisePropertyChanged(nameof(HasLoginError));
            }
        }
    }

    public bool HasLoginError => !string.IsNullOrEmpty(LoginError);

    public string AccountLabel => _account?.EmailAddress ?? "Account Gmail";
    public string AccountName => string.IsNullOrWhiteSpace(_account?.DisplayName) ? AccountLabel : _account!.DisplayName;

    public string AccountInitials
    {
        get
        {
            var source = _account is null
                ? (string.IsNullOrWhiteSpace(DisplayName) ? EmailAddress : DisplayName)
                : (string.IsNullOrWhiteSpace(_account.DisplayName) ? _account.EmailAddress : _account.DisplayName);
            var initials = string.Concat(source.Split([' ', '.', '@'], StringSplitOptions.RemoveEmptyEntries)
                .Take(2)
                .Select(part => char.ToUpperInvariant(part[0])));
            return initials.Length == 0 ? "?" : initials;
        }
    }

    public bool IsConnected => _account is not null && _password is not null;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                FilterMessages();
            }
        }
    }

    public string OutgoingTo { get => _outgoingTo; set => SetProperty(ref _outgoingTo, value); }
    public string OutgoingSubject { get => _outgoingSubject; set => SetProperty(ref _outgoingSubject, value); }
    public string OutgoingBody { get => _outgoingBody; set => SetProperty(ref _outgoingBody, value); }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                NotifyCommands();
            }
        }
    }

    public bool IsLoadingList { get => _isLoadingList; private set => SetProperty(ref _isLoadingList, value); }
    public bool IsLoadingMessage { get => _isLoadingMessage; private set => SetProperty(ref _isLoadingMessage, value); }

    public bool IsSettingsOpen { get => _isSettingsOpen; set => SetProperty(ref _isSettingsOpen, value); }
    public bool IsComposing { get => _isComposing; set => SetProperty(ref _isComposing, value); }

    public MailMessageContent? CurrentMessage
    {
        get => _currentMessage;
        private set
        {
            if (SetProperty(ref _currentMessage, value))
            {
                RaisePropertyChanged(nameof(HasMessage));
                RaisePropertyChanged(nameof(CurrentDate));
                RaisePropertyChanged(nameof(CurrentSenderInitial));
                NotifyCommands();
            }
        }
    }

    public bool HasMessage => _currentMessage is not null;
    public string CurrentDate => _currentMessage is null ? string.Empty : _currentMessage.Date.ToLocalTime().ToString("dddd d MMMM yyyy, HH:mm");
    public string CurrentSenderInitial => _selectedMessage?.SenderInitial ?? "?";

    public string ListTitle => SelectedFolder?.DisplayName ?? "Messaggi";
    public string ListSubtitle => _allMessages.Count == 0
        ? (IsScheduledView ? "Nessun invio programmato" : AccountLabel)
        : IsScheduledView
            ? $"{_allMessages.Count} messaggi in attesa di invio"
            : $"{_allMessages.Count} messaggi · {_allMessages.Count(m => m.IsUnread)} non letti";

    public bool IsScheduledView => SelectedFolder?.Kind == MailFolderKind.Scheduled;
    public bool IsMailView => !IsScheduledView;

    public MailFolderInfo? SelectedFolder
    {
        get => _selectedFolder;
        private set
        {
            if (SetProperty(ref _selectedFolder, value))
            {
                RaisePropertyChanged(nameof(ListTitle));
                RaisePropertyChanged(nameof(IsScheduledView));
                RaisePropertyChanged(nameof(IsMailView));
                NotifyCommands();
                if (value is not null && IsConnected && !_suppressFolderLoad)
                {
                    _ = LoadMessagesAsync(value);
                }
            }
        }
    }

    /// <summary>Selection in the "Cartelle" list.</summary>
    public MailFolderInfo? SelectedSystemFolder
    {
        get => _selectedSystemFolder;
        set
        {
            if (!SetProperty(ref _selectedSystemFolder, value) || value is null)
            {
                return;
            }

            if (_selectedLabelNode is not null)
            {
                _selectedLabelNode = null;
                RaisePropertyChanged(nameof(SelectedLabelNode));
            }

            SelectedFolder = value;
        }
    }

    /// <summary>Selection in the "Etichette" tree.</summary>
    public FolderNode? SelectedLabelNode
    {
        get => _selectedLabelNode;
        set
        {
            if (!SetProperty(ref _selectedLabelNode, value) || value is null)
            {
                return;
            }

            if (value.Folder is null)
            {
                // A pure group (its parent label does not exist on Gmail): just open/close it.
                value.IsExpanded = !value.IsExpanded;
                return;
            }

            if (_selectedSystemFolder is not null)
            {
                _selectedSystemFolder = null;
                RaisePropertyChanged(nameof(SelectedSystemFolder));
            }

            SelectedFolder = value.Folder;
        }
    }

    public MailMessageSummary? SelectedMessage
    {
        get => _selectedMessage;
        set
        {
            if (SetProperty(ref _selectedMessage, value))
            {
                NotifyCommands();
                if (value is not null && IsConnected)
                {
                    _ = LoadMessageAsync(value);
                }
            }
        }
    }

    /// <summary>Multiple selection from the message list (Ctrl/Shift + click).</summary>
    public void SetSelectedMessages(IEnumerable<MailMessageSummary> messages)
    {
        _selectedMessages = messages.ToList();
        RaisePropertyChanged(nameof(SelectionLabel));
        RaisePropertyChanged(nameof(HasMultipleSelection));
        NotifyCommands();
    }

    private IReadOnlyList<MailMessageSummary> ActionTargets =>
        _selectedMessages.Count > 0 ? _selectedMessages
        : _selectedMessage is not null ? [_selectedMessage]
        : [];

    public bool HasMultipleSelection => _selectedMessages.Count > 1;
    public string SelectionLabel => $"{_selectedMessages.Count} messaggi selezionati";

    /// <summary>Loads the saved account and, if the keychain holds the password, signs in automatically.</summary>
    public async Task InitializeAsync()
    {
        try
        {
            var account = await _settingsStore.LoadAsync();
            if (account is null)
            {
                Status = "Benvenuto! Accedi con il tuo account Gmail.";
                IsSettingsOpen = true;
                return;
            }

            DisplayName = account.DisplayName;
            EmailAddress = account.EmailAddress;
            _account = account;
            RaiseAccountChanged();

            string? saved = null;
            try
            {
                saved = await _credentialStore.GetPasswordAsync(account.EmailAddress);
            }
            catch (Exception exception)
            {
                Status = $"{CredentialStoreName} non accessibile: {exception.Message}";
            }

            if (string.IsNullOrEmpty(saved))
            {
                IsSettingsOpen = true;
                Status = "Inserisci la password per le app per accedere.";
                return;
            }

            IsSettingsOpen = false;
            if (await SignInAsync(account, saved, persist: false))
            {
                await ProcessDueItemsAsync();
            }
        }
        catch (Exception exception)
        {
            Status = $"Impossibile leggere le impostazioni: {exception.Message}";
            IsSettingsOpen = true;
        }
    }

    private async Task ConnectAsync()
    {
        LoginError = string.Empty;
        var email = EmailAddress.Trim();
        if (!email.Contains('@'))
        {
            email += "@gmail.com";
            EmailAddress = email;
        }

        if (string.IsNullOrWhiteSpace(Password))
        {
            LoginError = "Inserisci la password per le app generata da Google.";
            return;
        }

        var account = BuildAccount(email);
        var password = Password;
        if (await SignInAsync(account, password, persist: true))
        {
            Password = string.Empty;
            await ProcessDueItemsAsync();
        }
    }

    private async Task<bool> SignInAsync(AccountSettings account, string password, bool persist)
    {
        IsBusy = true;
        Status = $"Connessione a Gmail come {account.EmailAddress}…";
        try
        {
            await _mailService.VerifyAsync(account, password);

            _account = account;
            _password = password;
            RaiseAccountChanged();

            if (persist)
            {
                await _settingsStore.SaveAsync(account);
                await PersistPasswordAsync(account, password);
            }

            IsSettingsOpen = false;
            await LoadFoldersAsync(selectFullName: null, reloadMessages: true);
            return true;
        }
        catch (MailKit.Security.AuthenticationException exception)
        {
            _password = null;
            RaiseAccountChanged();
            IsSettingsOpen = true;
            LoginError =
                "Google ha rifiutato l'accesso. Serve una password per le app (16 lettere), non la " +
                "password del tuo account: attiva la verifica in due passaggi e generala su " +
                "myaccount.google.com/apppasswords. Verifica anche che IMAP sia attivo in Gmail.";
            Status = $"Accesso negato: {exception.Message}";
            if (!persist)
            {
                // The saved password is no longer valid (revoked?): forget it.
                await TryClearPasswordAsync(account.EmailAddress);
            }

            return false;
        }
        catch (Exception exception)
        {
            _password = null;
            RaiseAccountChanged();
            IsSettingsOpen = true;
            LoginError = $"Connessione non riuscita: {exception.Message}";
            Status = LoginError;
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task PersistPasswordAsync(AccountSettings account, string password)
    {
        try
        {
            if (RememberPassword)
            {
                await _credentialStore.SetPasswordAsync(account.EmailAddress, password);
            }
            else
            {
                await _credentialStore.ClearAsync(account.EmailAddress);
            }
        }
        catch (Exception exception)
        {
            Status = $"Connesso, ma non è stato possibile salvare la password in {CredentialStoreName}: {exception.Message}";
        }
    }

    private async Task TryClearPasswordAsync(string account)
    {
        try
        {
            await _credentialStore.ClearAsync(account);
        }
        catch
        {
            // Not fatal.
        }
    }

    /// <summary>
    /// Reloads folders and counters, rebuilding the label tree while keeping expanded groups and
    /// the current selection.
    /// </summary>
    private async Task LoadFoldersAsync(string? selectFullName, bool reloadMessages)
    {
        if (!TryGetConnection(out var account, out var password))
        {
            return;
        }

        var folders = await _mailService.GetFoldersAsync(account, password);
        selectFullName ??= SelectedFolder?.FullName;

        _suppressFolderLoad = true;
        try
        {
            Folders.Clear();
            Folders.AddRange(folders);

            SystemFolders.Clear();
            foreach (var folder in folders.Where(f => f.IsSystem))
            {
                SystemFolders.Add(folder);
            }

            SystemFolders.Add(BuildScheduledFolder());
            var insertAt = SystemFolders.ToList().FindIndex(f => f.Kind > MailFolderKind.Scheduled);
            if (insertAt >= 0)
            {
                var scheduled = SystemFolders[^1];
                SystemFolders.RemoveAt(SystemFolders.Count - 1);
                SystemFolders.Insert(insertAt, scheduled);
            }

            LabelTree.Clear();
            var expanded = new HashSet<string>(_state.ExpandedFolders, StringComparer.Ordinal);
            foreach (var root in FolderNode.BuildTree(folders.Where(f => !f.IsSystem), expanded, OnNodeExpandedChanged))
            {
                LabelTree.Add(root);
            }

            _selectedSystemFolder = null;
            _selectedLabelNode = null;

            var target = SystemFolders.FirstOrDefault(f => f.FullName == selectFullName);
            FolderNode? targetNode = null;
            if (target is null && selectFullName is not null)
            {
                targetNode = LabelTree.SelectMany(n => n.SelfAndDescendants())
                    .FirstOrDefault(n => n.Folder?.FullName == selectFullName);
                target = targetNode?.Folder;
            }

            target ??= SystemFolders.FirstOrDefault(f => f.Kind == MailFolderKind.Inbox) ?? SystemFolders.FirstOrDefault();
            if (targetNode is not null)
            {
                _selectedLabelNode = targetNode;
            }
            else
            {
                _selectedSystemFolder = target;
            }

            RaisePropertyChanged(nameof(SelectedSystemFolder));
            RaisePropertyChanged(nameof(SelectedLabelNode));
            _selectedFolder = null;
            SelectedFolder = target;
        }
        finally
        {
            _suppressFolderLoad = false;
        }

        if (reloadMessages && SelectedFolder is { } selected)
        {
            await LoadMessagesAsync(selected);
        }
    }

    private void OnNodeExpandedChanged(FolderNode node)
    {
        _state.ExpandedFolders.Remove(node.Path);
        if (node.IsExpanded)
        {
            _state.ExpandedFolders.Add(node.Path);
        }

        SaveState();
    }

    private void SaveState()
    {
        try
        {
            _stateStore.Save(_state);
        }
        catch (Exception exception)
        {
            Status = $"Impossibile salvare lo stato locale: {exception.Message}";
        }
    }

    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            Status = "Aggiornamento…";
            await LoadFoldersAsync(SelectedFolder?.FullName, reloadMessages: true);
        }
        catch (Exception exception)
        {
            Status = $"Errore durante l'aggiornamento: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Updates counters after an action without reloading the message list.</summary>
    private async Task RefreshCountersAsync()
    {
        try
        {
            await LoadFoldersAsync(SelectedFolder?.FullName, reloadMessages: false);
        }
        catch (Exception exception)
        {
            Status = $"Impossibile aggiornare i contatori: {exception.Message}";
        }
    }

    private async Task LoadMessagesAsync(MailFolderInfo folder)
    {
        if (folder.Kind == MailFolderKind.Scheduled)
        {
            ++_listVersion;
            ShowScheduledMessages();
            return;
        }

        if (!TryGetConnection(out var account, out var password))
        {
            return;
        }

        var version = ++_listVersion;
        IsLoadingList = true;
        Status = $"Caricamento di {folder.DisplayName}…";
        try
        {
            var messages = await _mailService.GetMessagesAsync(account, password, folder.FullName, 150);
            if (version != _listVersion)
            {
                return;
            }

            if (folder.Kind == MailFolderKind.Snoozed)
            {
                foreach (var message in messages)
                {
                    var snooze = _state.Snoozed.FirstOrDefault(s => s.MessageId == message.MessageId);
                    message.Note = snooze is null ? null : "Torna in arrivo " + FormatWhen(snooze.Until);
                }
            }

            _allMessages = [.. messages];
            FilterMessages();
            RaisePropertyChanged(nameof(ListSubtitle));
            Status = $"Connesso come {account.EmailAddress}";

            if (Messages.FirstOrDefault() is { } first)
            {
                SelectedMessage = first;
            }
            else
            {
                SelectedMessage = null;
                CurrentMessage = null;
            }
        }
        catch (Exception exception)
        {
            if (version == _listVersion)
            {
                Status = $"Impossibile caricare {folder.DisplayName}: {exception.Message}";
            }
        }
        finally
        {
            if (version == _listVersion)
            {
                IsLoadingList = false;
            }
        }
    }

    private async Task LoadMessageAsync(MailMessageSummary summary)
    {
        if (IsScheduledView)
        {
            ShowScheduledMessage(summary);
            return;
        }

        if (SelectedFolder is not { } folder || !TryGetConnection(out var account, out var password))
        {
            return;
        }

        var version = ++_messageVersion;
        IsLoadingMessage = true;
        try
        {
            var message = await _mailService.GetMessageAsync(account, password, folder.FullName, summary.Id);
            if (version == _messageVersion)
            {
                CurrentMessage = message;
            }

            if (summary.IsUnread)
            {
                // Like Gmail: opening a message marks it as read.
                summary.IsUnread = false;
                RaisePropertyChanged(nameof(ListSubtitle));
                await _mailService.SetSeenAsync(account, password, folder.FullName, [summary.Id], true);
            }
        }
        catch (Exception exception)
        {
            if (version == _messageVersion)
            {
                Status = $"Impossibile aprire il messaggio: {exception.Message}";
            }
        }
        finally
        {
            if (version == _messageVersion)
            {
                IsLoadingMessage = false;
            }
        }
    }

    private Task OpenComposeAsync()
    {
        ResetCompose("Nuovo messaggio");
        OutgoingTo = string.Empty;
        OutgoingSubject = string.Empty;
        OutgoingBody = string.Empty;
        IsComposing = true;
        return Task.CompletedTask;
    }

    private Task ReplyAsync()
    {
        if (_currentMessage is not { } message)
        {
            return Task.CompletedTask;
        }

        ResetCompose("Rispondi");
        OutgoingTo = message.From;
        OutgoingSubject = message.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase)
            ? message.Subject
            : "Re: " + message.Subject;
        var quoted = string.Join(Environment.NewLine,
            message.Body.Split('\n').Select(line => "> " + line.TrimEnd('\r')));
        OutgoingBody = $"{Environment.NewLine}{Environment.NewLine}Il {message.Date.ToLocalTime():g}, {message.From} ha scritto:{Environment.NewLine}{quoted}";
        IsComposing = true;
        return Task.CompletedTask;
    }

    private Task CancelComposeAsync()
    {
        IsComposing = false;
        return Task.CompletedTask;
    }

    private Task OpenSettingsAsync()
    {
        LoginError = string.Empty;
        IsSettingsOpen = true;
        return Task.CompletedTask;
    }

    private Task CloseSettingsAsync()
    {
        IsSettingsOpen = false;
        return Task.CompletedTask;
    }

    private async Task LogoutAsync()
    {
        if (_account is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await TryClearPasswordAsync(_account.EmailAddress);
            await _mailService.DisconnectAsync();
            _password = null;
            Folders.Clear();
            SystemFolders.Clear();
            LabelTree.Clear();
            Messages.Clear();
            _allMessages = [];
            _selectedFolder = null;
            RaisePropertyChanged(nameof(SelectedFolder));
            RaisePropertyChanged(nameof(ListTitle));
            RaisePropertyChanged(nameof(ListSubtitle));
            CurrentMessage = null;
            RaiseAccountChanged();
            IsSettingsOpen = true;
            Status = $"Disconnesso. La password è stata rimossa da {CredentialStoreName}.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static Task OpenAppPasswordsAsync()
    {
        try
        {
            PlatformLauncher.Open(AppPasswordsUrl);
        }
        catch
        {
            // No browser launcher available.
        }

        return Task.CompletedTask;
    }

    private async Task SendAsync()
    {
        if (!TryGetConnection(out var account, out var password))
        {
            return;
        }

        if (IsOutgoingOverLimit)
        {
            Status = "Gli allegati superano il limite di 25 MB di Gmail: rimuovine qualcuno.";
            return;
        }

        IsBusy = true;
        Status = OutgoingAttachments.Count > 0 ? "Invio in corso (caricamento allegati)…" : "Invio in corso…";
        try
        {
            await _mailService.SendAsync(account, password,
                new OutgoingMessage(OutgoingTo, OutgoingSubject, OutgoingBody, BuildOutgoingAttachments()));
            IsComposing = false;
            OutgoingAttachments.Clear();
            Status = "Messaggio inviato.";
        }
        catch (Exception exception)
        {
            Status = $"Invio non riuscito: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private AccountSettings BuildAccount(string email) => new()
    {
        DisplayName = DisplayName.Trim(),
        EmailAddress = email,
        ImapHost = "imap.gmail.com",
        ImapPort = 993,
        ImapUseSsl = true,
        SmtpHost = "smtp.gmail.com",
        SmtpPort = 587,
        SmtpUseSsl = true,
        UserName = email
    };

    private void FilterMessages()
    {
        var query = SearchText.Trim();
        var results = string.IsNullOrWhiteSpace(query)
            ? _allMessages
            : _allMessages.Where(message =>
                message.Subject.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                message.From.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                message.Preview.Contains(query, StringComparison.OrdinalIgnoreCase));

        Messages.Clear();
        foreach (var message in results)
        {
            Messages.Add(message);
        }
    }

    private bool TryGetConnection(out AccountSettings account, out string password)
    {
        account = _account!;
        password = _password ?? string.Empty;
        if (_account is null || _password is null)
        {
            Status = "Accedi prima al tuo account Gmail.";
            IsSettingsOpen = true;
            return false;
        }

        return true;
    }

    private void RaiseAccountChanged()
    {
        RaisePropertyChanged(nameof(IsConnected));
        RaisePropertyChanged(nameof(AccountLabel));
        RaisePropertyChanged(nameof(AccountName));
        RaisePropertyChanged(nameof(AccountInitials));
        RaisePropertyChanged(nameof(ListSubtitle));
        NotifyCommands();
    }

    /// <summary>Re-evaluates every command (e.g. once the window provides file dialogs).</summary>
    public void RefreshCommandStates() => NotifyCommands();

    private void NotifyCommands()
    {
        ConnectCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        SendCommand.RaiseCanExecuteChanged();
        OpenComposeCommand.RaiseCanExecuteChanged();
        CancelComposeCommand.RaiseCanExecuteChanged();
        OpenSettingsCommand.RaiseCanExecuteChanged();
        CloseSettingsCommand.RaiseCanExecuteChanged();
        LogoutCommand.RaiseCanExecuteChanged();
        ReplyCommand.RaiseCanExecuteChanged();
        NotifyActionCommands();
        NotifySchedulingCommands();
        NotifyAttachmentCommands();
    }
}
