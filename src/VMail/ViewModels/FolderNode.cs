using System.Collections.ObjectModel;
using Avalonia.Media;
using VMail.Models;

namespace VMail.ViewModels;

/// <summary>
/// Node of the label tree. Gmail nested labels ("Lavori/Kiraz") become children of "Lavori".
/// A node without <see cref="Folder"/> is a group whose parent label does not exist on Gmail.
/// </summary>
public sealed class FolderNode : ObservableObject
{
    private bool _isExpanded;
    private readonly Action<FolderNode>? _onExpandedChanged;

    public FolderNode(string path, string name, MailFolderInfo? folder, Action<FolderNode>? onExpandedChanged)
    {
        Path = path;
        Name = name;
        Folder = folder;
        _onExpandedChanged = onExpandedChanged;
        Children.CollectionChanged += (_, _) => RaiseCounters();
    }

    /// <summary>Full label path ("Lavori/Kiraz").</summary>
    public string Path { get; }
    public string Name { get; }
    public MailFolderInfo? Folder { get; }
    public ObservableCollection<FolderNode> Children { get; } = [];

    public bool IsSelectable => Folder is not null;
    public bool HasChildren => Children.Count > 0;
    public Geometry Icon => (Folder ?? new MailFolderInfo(Path, Name, 0)).Icon;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                RaiseCounters();
                _onExpandedChanged?.Invoke(this);
            }
        }
    }

    public int OwnUnread => Folder?.UnreadCount ?? 0;
    public int TotalUnread => OwnUnread + Children.Sum(child => child.TotalUnread);

    /// <summary>When the group is collapsed the badge shows the unread messages of all sub-labels.</summary>
    public int BadgeCount => IsExpanded || !HasChildren ? OwnUnread : TotalUnread;
    public bool HasBadge => BadgeCount > 0;

    public FontWeight NameWeight => BadgeCount > 0 ? FontWeight.SemiBold : FontWeight.Normal;

    public IEnumerable<FolderNode> SelfAndDescendants()
    {
        yield return this;
        foreach (var descendant in Children.SelectMany(child => child.SelfAndDescendants()))
        {
            yield return descendant;
        }
    }

    private void RaiseCounters()
    {
        RaisePropertyChanged(nameof(HasChildren));
        RaisePropertyChanged(nameof(TotalUnread));
        RaisePropertyChanged(nameof(BadgeCount));
        RaisePropertyChanged(nameof(HasBadge));
        RaisePropertyChanged(nameof(NameWeight));
    }

    /// <summary>Builds the tree from flat Gmail labels.</summary>
    public static List<FolderNode> BuildTree(
        IEnumerable<MailFolderInfo> labels,
        ISet<string> expanded,
        Action<FolderNode> onExpandedChanged)
    {
        var roots = new List<FolderNode>();
        var byPath = new Dictionary<string, FolderNode>(StringComparer.Ordinal);
        var folders = labels.ToDictionary(label => label.FullName, StringComparer.Ordinal);

        FolderNode GetOrCreate(string path, char separator)
        {
            if (byPath.TryGetValue(path, out var existing))
            {
                return existing;
            }

            var cut = path.LastIndexOf(separator);
            var name = cut < 0 ? path : path[(cut + 1)..];
            folders.TryGetValue(path, out var folder);
            var node = new FolderNode(path, name, folder, onExpandedChanged) { _isExpanded = expanded.Contains(path) };
            byPath[path] = node;

            if (cut < 0)
            {
                roots.Add(node);
            }
            else
            {
                GetOrCreate(path[..cut], separator).Children.Add(node);
            }

            return node;
        }

        foreach (var label in folders.Values.OrderBy(l => l.FullName, StringComparer.CurrentCultureIgnoreCase))
        {
            GetOrCreate(label.FullName, label.Separator);
        }

        return roots;
    }
}
