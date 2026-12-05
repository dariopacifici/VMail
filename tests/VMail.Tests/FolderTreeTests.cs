using VMail.Models;
using VMail.ViewModels;
using Xunit;

namespace VMail.Tests;

public sealed class FolderTreeTests
{
    private static MailFolderInfo Label(string path, int unread = 0) =>
        new(path, path, 10, unread, MailFolderKind.Label, '/');

    [Fact]
    public void NestedLabelsBecomeChildrenOfTheirParent()
    {
        var roots = FolderNode.BuildTree(
            [Label("Lavori"), Label("Lavori/Kiraz"), Label("Lavori/Vaticano"), Label("Spese")],
            new HashSet<string>(), _ => { });

        Assert.Equal(["Lavori", "Spese"], roots.Select(r => r.Name));
        Assert.Equal(["Kiraz", "Vaticano"], roots[0].Children.Select(c => c.Name));
        Assert.Equal("Lavori/Kiraz", roots[0].Children[0].Path);
    }

    [Fact]
    public void MissingParentBecomesANonSelectableGroup()
    {
        var roots = FolderNode.BuildTree([Label("Scuola/Ventotene")], new HashSet<string>(), _ => { });

        var group = Assert.Single(roots);
        Assert.False(group.IsSelectable);
        Assert.Equal("Ventotene", Assert.Single(group.Children).Name);
    }

    [Fact]
    public void CollapsedGroupShowsUnreadOfAllSubLabels()
    {
        var expanded = new HashSet<string>();
        var roots = FolderNode.BuildTree(
            [Label("Lavori", 1), Label("Lavori/Kiraz", 3), Label("Lavori/Kiraz/2026", 2)], expanded, _ => { });
        var lavori = roots[0];

        Assert.False(lavori.IsExpanded);
        Assert.Equal(6, lavori.BadgeCount);

        lavori.IsExpanded = true;
        Assert.Equal(1, lavori.BadgeCount);
    }

    [Fact]
    public void ExpandedStateIsRestoredAndReported()
    {
        var changes = new List<string>();
        var roots = FolderNode.BuildTree(
            [Label("Lavori"), Label("Lavori/Kiraz")], new HashSet<string> { "Lavori" }, n => changes.Add(n.Path));

        Assert.True(roots[0].IsExpanded);
        roots[0].IsExpanded = false;
        Assert.Equal(["Lavori"], changes);
    }
}
