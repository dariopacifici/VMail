using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using VMail.Models;
using VMail.ViewModels;

namespace VMail.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ComposeCard.AddHandler(DragDrop.DragEnterEvent, OnComposeDragOver);
        ComposeCard.AddHandler(DragDrop.DragOverEvent, OnComposeDragOver);
        ComposeCard.AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropHint.Classes.Set("active", false));
        ComposeCard.AddHandler(DragDrop.DropEvent, OnComposeDrop);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ViewModel is { } vm)
        {
            vm.FileDialogs = new FileDialogs(this);
            vm.RefreshCommandStates();
        }
    }

    private static bool HasFiles(DragEventArgs e) => e.DataTransfer.Contains(DataFormat.File);

    private void OnComposeDragOver(object? sender, DragEventArgs e)
    {
        var files = HasFiles(e);
        e.DragEffects = files ? DragDropEffects.Copy : DragDropEffects.None;
        DropHint.Classes.Set("active", files);
    }

    private async void OnComposeDrop(object? sender, DragEventArgs e)
    {
        DropHint.Classes.Set("active", false);
        if (ViewModel is not { } vm || e.DataTransfer.TryGetFiles() is not { } items)
        {
            return;
        }

        var paths = items.Select(item => item.TryGetLocalPath()).OfType<string>().ToList();
        await vm.AddAttachmentFilesAsync(paths);
    }

    private void OnAttachmentDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as Control)?.DataContext is MailAttachment attachment)
        {
            ViewModel?.OpenAttachmentCommand.Execute(attachment);
        }
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    private void OnMessageSelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        ViewModel?.SetSelectedMessages(MessageList.SelectedItems?.OfType<MailMessageSummary>() ?? []);

    /// <summary>Builds "Sposta in…" from the current label tree each time it opens.</summary>
    private void OnMoveMenuOpening(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm || sender is not MenuFlyout menu)
        {
            return;
        }

        menu.Items.Clear();
        menu.Items.Add(new MenuItem { Header = "Sposta in…", IsEnabled = false, FontWeight = Avalonia.Media.FontWeight.SemiBold });
        foreach (var target in vm.GetMoveTargets())
        {
            menu.Items.Add(new MenuItem
            {
                Header = new string(' ', target.Depth * 4) + target.Display,
                Command = vm.MoveToCommand,
                CommandParameter = target.FullName
            });
        }
    }

    private static FolderNode? NodeOf(object? sender) => (sender as MenuItem)?.DataContext as FolderNode;

    private void OnNewSubLabel(object? sender, RoutedEventArgs e)
    {
        if (NodeOf(sender) is { } node)
        {
            ViewModel?.BeginNewLabel(node);
        }
    }

    private void OnRenameLabel(object? sender, RoutedEventArgs e)
    {
        if (NodeOf(sender) is { } node)
        {
            ViewModel?.BeginRenameLabel(node);
        }
    }

    private void OnDeleteLabel(object? sender, RoutedEventArgs e)
    {
        if (NodeOf(sender) is { } node)
        {
            ViewModel?.BeginDeleteLabel(node);
        }
    }
}
