using System.Collections.ObjectModel;
using System.Diagnostics;
using VMail.Models;
using VMail.Services;

namespace VMail.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    public const string AppPasswordsUrl = "https://myaccount.google.com/apppasswords";

    private readonly ISettingsStore _settingsStore;
    private readonly ICredentialStore _credentialStore;
    private readonly IMailService _mailService;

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
    private MailMessageSummary? _selectedMessage;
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

    public MainWindowViewModel(
        ISettingsStore settingsStore,
        ICredentialStore credentialStore,
        IMailService mailService)
    {
        _settingsStore = settingsStore;
        _credentialStore = credentialStore;
        _mailService = mailService;

        ConnectCommand = new AsyncRelayCommand(ConnectAsync, () => !IsBusy);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy && IsConnected);
        SendCommand = new AsyncRelayCommand(SendAsync, () => !IsBusy && IsConnected);
        OpenComposeCommand = new AsyncRelayCommand(OpenComposeAsync, () => IsConnected);
        CancelComposeCommand = new AsyncRelayCommand(CancelComposeAsync);
        OpenSettingsCommand = new AsyncRelayCommand(OpenSettingsAsync, () => !IsBusy);
        CloseSettingsCommand = new AsyncRelayCommand(CloseSettingsAsync, () => IsConnected);
        LogoutCommand = new AsyncRelayCommand(LogoutAsync, () => !IsBusy && _account is not null);
        OpenAppPasswordsCommand = new AsyncRelayCommand(OpenAppPasswordsAsync);
        ReplyCommand = new AsyncRelayCommand(ReplyAsync, () => IsConnected && _currentMessage is not null);
    }

    public ObservableCollection<MailFolderInfo> Folders { get; } = [];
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
        ? "La password viene cifrata in KDE Wallet: non dovrai reinserirla ai prossimi avvii."
        : "KDE Wallet non è disponibile: la password resterà solo in memoria fino alla chiusura.";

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
                ReplyCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasMessage => _currentMessage is not null;
    public string CurrentDate => _currentMessage is null ? string.Empty : _currentMessage.Date.ToLocalTime().ToString("dddd d MMMM yyyy, HH:mm");
    public string CurrentSenderInitial => _selectedMessage?.SenderInitial ?? "?";

    public string ListTitle => SelectedFolder?.DisplayName ?? "Messaggi";
    public string ListSubtitle => _allMessages.Count == 0
        ? AccountLabel
        : $"{_allMessages.Count} messaggi · {_allMessages.Count(m => m.IsUnread)} non letti";

    public MailFolderInfo? SelectedFolder
    {
        get => _selectedFolder;
        set
        {
            if (SetProperty(ref _selectedFolder, value))
            {
                RaisePropertyChanged(nameof(ListTitle));
                if (value is not null && IsConnected)
                {
                    _ = LoadMessagesAsync(value);
                }
            }
        }
    }

    public MailMessageSummary? SelectedMessage
    {
        get => _selectedMessage;
        set
        {
            if (SetProperty(ref _selectedMessage, value) && value is not null && IsConnected)
            {
                _ = LoadMessageAsync(value);
            }
        }
    }

    /// <summary>Loads the saved account and, if KWallet holds the password, signs in automatically.</summary>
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
                Status = $"KDE Wallet non accessibile: {exception.Message}";
            }

            if (string.IsNullOrEmpty(saved))
            {
                IsSettingsOpen = true;
                Status = "Inserisci la password per le app per accedere.";
                return;
            }

            IsSettingsOpen = false;
            await SignInAsync(account, saved, persist: false);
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
            await LoadFoldersAsync(selectFullName: null);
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

    private async Task LoadFoldersAsync(string? selectFullName)
    {
        if (!TryGetConnection(out var account, out var password))
        {
            return;
        }

        var folders = await _mailService.GetFoldersAsync(account, password);
        Folders.Clear();
        foreach (var folder in folders)
        {
            Folders.Add(folder);
        }

        var target = Folders.FirstOrDefault(f => f.FullName == selectFullName)
                     ?? Folders.FirstOrDefault(f => f.Kind == MailFolderKind.Inbox)
                     ?? Folders.FirstOrDefault();

        if (ReferenceEquals(target, _selectedFolder) || target is null)
        {
            if (target is not null)
            {
                await LoadMessagesAsync(target);
            }

            return;
        }

        // Setting the property triggers the message load.
        _selectedFolder = null;
        SelectedFolder = target;
    }

    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            Status = "Aggiornamento…";
            await LoadFoldersAsync(SelectedFolder?.FullName);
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

    private async Task LoadMessagesAsync(MailFolderInfo folder)
    {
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
            Messages.Clear();
            _allMessages = [];
            _selectedFolder = null;
            RaisePropertyChanged(nameof(SelectedFolder));
            RaisePropertyChanged(nameof(ListTitle));
            RaisePropertyChanged(nameof(ListSubtitle));
            CurrentMessage = null;
            RaiseAccountChanged();
            IsSettingsOpen = true;
            Status = "Disconnesso. La password è stata rimossa da KDE Wallet.";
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
            Process.Start(new ProcessStartInfo("xdg-open", AppPasswordsUrl) { UseShellExecute = false });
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

        IsBusy = true;
        Status = "Invio in corso…";
        try
        {
            await _mailService.SendAsync(account, password, new OutgoingMessage(OutgoingTo, OutgoingSubject, OutgoingBody));
            IsComposing = false;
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
    }
}
