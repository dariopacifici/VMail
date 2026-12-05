using VMail.Models;

namespace VMail.ViewModels;

/// <summary>Choice in the "Sotto-etichetta di" combo box.</summary>
public sealed record LabelParentOption(string? FullName, string Display)
{
    public override string ToString() => Display;
}

public sealed partial class MainWindowViewModel
{
    private bool _isLabelEditorOpen;
    private string _labelEditorTitle = string.Empty;
    private string _labelEditorName = string.Empty;
    private string _labelEditorError = string.Empty;
    private LabelParentOption? _labelEditorParent;
    private FolderNode? _labelBeingRenamed;
    private IReadOnlyList<LabelParentOption> _labelParentOptions = [];

    private bool _isConfirmOpen;
    private string _confirmTitle = string.Empty;
    private string _confirmText = string.Empty;
    private string _confirmButton = string.Empty;
    private Func<Task>? _confirmAction;

    public AsyncRelayCommand NewLabelCommand { get; private set; } = null!;
    public AsyncRelayCommand SaveLabelCommand { get; private set; } = null!;
    public AsyncRelayCommand CancelLabelEditorCommand { get; private set; } = null!;
    public AsyncRelayCommand ConfirmCommand { get; private set; } = null!;
    public AsyncRelayCommand CancelConfirmCommand { get; private set; } = null!;
    public AsyncRelayCommand ToggleFoldersSectionCommand { get; private set; } = null!;
    public AsyncRelayCommand ToggleLabelsSectionCommand { get; private set; } = null!;
    public AsyncRelayCommand ExpandAllLabelsCommand { get; private set; } = null!;
    public AsyncRelayCommand CollapseAllLabelsCommand { get; private set; } = null!;

    public bool IsLabelEditorOpen { get => _isLabelEditorOpen; private set => SetProperty(ref _isLabelEditorOpen, value); }
    public string LabelEditorTitle { get => _labelEditorTitle; private set => SetProperty(ref _labelEditorTitle, value); }
    public string LabelEditorName { get => _labelEditorName; set => SetProperty(ref _labelEditorName, value); }
    public LabelParentOption? LabelEditorParent { get => _labelEditorParent; set => SetProperty(ref _labelEditorParent, value); }
    public IReadOnlyList<LabelParentOption> LabelParentOptions { get => _labelParentOptions; private set => SetProperty(ref _labelParentOptions, value); }

    public string LabelEditorError
    {
        get => _labelEditorError;
        private set
        {
            if (SetProperty(ref _labelEditorError, value))
            {
                RaisePropertyChanged(nameof(HasLabelEditorError));
            }
        }
    }

    public bool HasLabelEditorError => !string.IsNullOrEmpty(LabelEditorError);

    public bool IsConfirmOpen { get => _isConfirmOpen; private set => SetProperty(ref _isConfirmOpen, value); }
    public string ConfirmTitle { get => _confirmTitle; private set => SetProperty(ref _confirmTitle, value); }
    public string ConfirmText { get => _confirmText; private set => SetProperty(ref _confirmText, value); }
    public string ConfirmButton { get => _confirmButton; private set => SetProperty(ref _confirmButton, value); }

    public bool IsFoldersSectionExpanded => !_state.FoldersSectionCollapsed;
    public bool IsLabelsSectionExpanded => !_state.LabelsSectionCollapsed;

    private void InitializeLabels()
    {
        NewLabelCommand = new AsyncRelayCommand(() => { BeginNewLabel(null); return Task.CompletedTask; }, () => IsConnected);
        SaveLabelCommand = new AsyncRelayCommand(SaveLabelAsync, () => !IsBusy);
        CancelLabelEditorCommand = new AsyncRelayCommand(() => { IsLabelEditorOpen = false; return Task.CompletedTask; });
        ConfirmCommand = new AsyncRelayCommand(RunConfirmAsync, () => !IsBusy);
        CancelConfirmCommand = new AsyncRelayCommand(() => { IsConfirmOpen = false; return Task.CompletedTask; });

        ToggleFoldersSectionCommand = new AsyncRelayCommand(() =>
        {
            _state.FoldersSectionCollapsed = !_state.FoldersSectionCollapsed;
            RaisePropertyChanged(nameof(IsFoldersSectionExpanded));
            SaveState();
            return Task.CompletedTask;
        });
        ToggleLabelsSectionCommand = new AsyncRelayCommand(() =>
        {
            _state.LabelsSectionCollapsed = !_state.LabelsSectionCollapsed;
            RaisePropertyChanged(nameof(IsLabelsSectionExpanded));
            SaveState();
            return Task.CompletedTask;
        });
        ExpandAllLabelsCommand = new AsyncRelayCommand(() => { SetAllExpanded(true); return Task.CompletedTask; });
        CollapseAllLabelsCommand = new AsyncRelayCommand(() => { SetAllExpanded(false); return Task.CompletedTask; });
    }

    private void SetAllExpanded(bool expanded)
    {
        foreach (var node in LabelTree.SelectMany(n => n.SelfAndDescendants()).Where(n => n.HasChildren))
        {
            node.IsExpanded = expanded;
        }
    }

    /// <summary>Opens the editor to create a label, optionally as a child of <paramref name="parent"/>.</summary>
    public void BeginNewLabel(FolderNode? parent)
    {
        _labelBeingRenamed = null;
        LabelEditorTitle = parent is null ? "Nuova etichetta" : $"Nuova sotto-etichetta di «{parent.Name}»";
        LabelEditorName = string.Empty;
        LabelEditorError = string.Empty;
        LabelParentOptions = BuildParentOptions(exclude: null);
        LabelEditorParent = LabelParentOptions.FirstOrDefault(o => o.FullName == parent?.Path) ?? LabelParentOptions[0];
        IsLabelEditorOpen = true;
    }

    /// <summary>Opens the editor to rename a label or move it under another one.</summary>
    public void BeginRenameLabel(FolderNode node)
    {
        _labelBeingRenamed = node;
        LabelEditorTitle = $"Modifica etichetta «{node.Name}»";
        LabelEditorName = node.Name;
        LabelEditorError = string.Empty;
        LabelParentOptions = BuildParentOptions(exclude: node);
        var cut = node.Path.LastIndexOf(node.Folder?.Separator ?? '/');
        var parentPath = cut < 0 ? null : node.Path[..cut];
        LabelEditorParent = LabelParentOptions.FirstOrDefault(o => o.FullName == parentPath) ?? LabelParentOptions[0];
        IsLabelEditorOpen = true;
    }

    public void BeginDeleteLabel(FolderNode node)
    {
        var children = node.SelfAndDescendants().Count() - 1;
        ConfirmTitle = $"Eliminare l'etichetta «{node.Name}»?";
        ConfirmText = (children > 0
                          ? $"Verranno eliminate anche le sue {children} sotto-etichette. "
                          : string.Empty) +
                      "I messaggi NON vengono cancellati: restano in «Tutti i messaggi» e nelle altre etichette.";
        ConfirmButton = "Elimina etichetta";
        _confirmAction = () => DeleteLabelAsync(node);
        IsConfirmOpen = true;
    }

    private IReadOnlyList<LabelParentOption> BuildParentOptions(FolderNode? exclude)
    {
        var excluded = exclude?.SelfAndDescendants().Select(n => n.Path).ToHashSet() ?? [];
        var options = new List<LabelParentOption> { new(null, "— Nessuna (etichetta principale) —") };
        foreach (var node in LabelTree.SelectMany(n => n.SelfAndDescendants()))
        {
            if (node.Folder is not null && !excluded.Contains(node.Path))
            {
                var depth = node.Path.Count(c => c == node.Folder.Separator);
                options.Add(new LabelParentOption(node.Path, new string(' ', depth * 4) + node.Name));
            }
        }

        return options;
    }

    private async Task SaveLabelAsync()
    {
        if (!TryGetConnection(out var account, out var password))
        {
            return;
        }

        var name = LabelEditorName.Trim();
        if (name.Length == 0)
        {
            LabelEditorError = "Scrivi un nome per l'etichetta.";
            return;
        }

        if (name.Contains('/'))
        {
            LabelEditorError = "Il nome non può contenere «/»: per creare un gruppo scegli l'etichetta superiore.";
            return;
        }

        var parent = LabelEditorParent?.FullName;
        var newPath = parent is null ? name : parent + "/" + name;
        IsBusy = true;
        try
        {
            if (_labelBeingRenamed is { } node)
            {
                await _mailService.RenameFolderAsync(account, password, node.Path, parent, name);
                // Keep groups open after the rename.
                RenameExpandedPaths(node.Path, newPath);
                if (parent is not null && !_state.ExpandedFolders.Contains(parent))
                {
                    _state.ExpandedFolders.Add(parent);
                }

                SaveState();
                Status = $"Etichetta rinominata in «{newPath}».";
            }
            else
            {
                await _mailService.CreateFolderAsync(account, password, parent, name);
                if (parent is not null && !_state.ExpandedFolders.Contains(parent))
                {
                    _state.ExpandedFolders.Add(parent);
                    SaveState();
                }

                Status = $"Etichetta «{newPath}» creata.";
            }

            IsLabelEditorOpen = false;
        }
        catch (Exception exception)
        {
            LabelEditorError = exception.Message;
            return;
        }
        finally
        {
            IsBusy = false;
        }

        var keepSelection = SelectedFolder?.FullName == _labelBeingRenamed?.Path ? newPath : SelectedFolder?.FullName;
        await LoadFoldersAsync(keepSelection, reloadMessages: false);
    }

    private void RenameExpandedPaths(string oldPath, string newPath)
    {
        for (var i = 0; i < _state.ExpandedFolders.Count; i++)
        {
            var path = _state.ExpandedFolders[i];
            if (path == oldPath)
            {
                _state.ExpandedFolders[i] = newPath;
            }
            else if (path.StartsWith(oldPath + "/", StringComparison.Ordinal))
            {
                _state.ExpandedFolders[i] = newPath + path[oldPath.Length..];
            }
        }
    }

    private async Task DeleteLabelAsync(FolderNode node)
    {
        if (!TryGetConnection(out var account, out var password))
        {
            return;
        }

        // Delete children first: Gmail would otherwise keep them as orphan labels.
        foreach (var child in node.SelfAndDescendants().Reverse().Where(n => n.Folder is not null))
        {
            await _mailService.DeleteFolderAsync(account, password, child.Path);
        }

        _state.ExpandedFolders.RemoveAll(p => p == node.Path || p.StartsWith(node.Path + "/", StringComparison.Ordinal));
        SaveState();
        Status = $"Etichetta «{node.Path}» eliminata.";

        var wasSelected = SelectedFolder is { } selected && node.SelfAndDescendants().Any(n => n.Folder == selected);
        await LoadFoldersAsync(wasSelected ? null : SelectedFolder?.FullName, reloadMessages: wasSelected);
    }

    private async Task RunConfirmAsync()
    {
        var action = _confirmAction;
        IsConfirmOpen = false;
        _confirmAction = null;
        if (action is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            Status = $"Operazione non riuscita: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
