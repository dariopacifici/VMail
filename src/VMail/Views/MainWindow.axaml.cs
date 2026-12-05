using Avalonia.Controls;
using Avalonia.Interactivity;
using VMail.Models;
using VMail.ViewModels;

namespace VMail.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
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
