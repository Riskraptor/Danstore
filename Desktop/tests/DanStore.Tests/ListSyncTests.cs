using System.Collections.ObjectModel;
using System.Collections.Specialized;
using DanStore.Core;

namespace DanStore.Tests;

public class ListSyncTests
{
    private sealed record Shown(string Text);

    private static (ObservableCollection<Shown> List, List<NotifyCollectionChangedAction> Changes, List<Shown> Before) Make(string items)
    {
        var list = new ObservableCollection<Shown>(items.Select(c => new Shown(c.ToString())));
        var changes = new List<NotifyCollectionChangedAction>();
        list.CollectionChanged += (_, e) => changes.Add(e.Action);
        return (list, changes, list.ToList());
    }

    private static int Sync(ObservableCollection<Shown> list, string items) =>
        list.SyncTo(items.Select(c => c.ToString()).ToList(), (s, t) => s.Text == t, t => new Shown(t));

    private static string Text(ObservableCollection<Shown> list) => string.Concat(list.Select(s => s.Text));

    [Fact]
    public void Nothing_changes_when_nothing_did()
    {
        var (list, changes, before) = Make("ABCD");
        Assert.Equal(0, Sync(list, "ABCD"));
        Assert.Empty(changes);
        Assert.Equal(before, list);
    }

    [Fact]
    public void A_new_first_item_is_one_insert_and_the_rest_stay()
    {
        var (list, changes, before) = Make("ABCD");
        Sync(list, "XABCD");
        Assert.Equal("XABCD", Text(list));
        Assert.Equal([NotifyCollectionChangedAction.Add], changes);
        Assert.Same(before[0], list[1]);
        Assert.Same(before[3], list[4]);
    }

    [Fact]
    public void A_changed_item_is_replaced_in_its_place()
    {
        var (list, changes, before) = Make("ABCD");
        Sync(list, "ABXD");
        Assert.Equal("ABXD", Text(list));
        Assert.Equal([NotifyCollectionChangedAction.Replace], changes);
        Assert.Same(before[3], list[3]);
    }

    [Fact]
    public void Gone_items_are_removed()
    {
        var (list, changes, _) = Make("ABCD");
        Sync(list, "ACD");
        Assert.Equal("ACD", Text(list));
        Assert.Equal([NotifyCollectionChangedAction.Remove], changes);

        var (shorter, _, _) = Make("ABCD");
        Sync(shorter, "AB");
        Assert.Equal("AB", Text(shorter));
    }

    [Fact]
    public void Swapped_items_move_without_being_rebuilt()
    {
        var (list, changes, before) = Make("ABCD");
        Sync(list, "BACD");
        Assert.Equal("BACD", Text(list));
        Assert.All(changes, c => Assert.Equal(NotifyCollectionChangedAction.Move, c));
        Assert.Same(before[0], list[1]);
        Assert.Same(before[1], list[0]);
    }

    [Theory]
    [InlineData("", "ABC")]
    [InlineData("ABC", "")]
    [InlineData("ABCDEF", "FEDCBA")]
    [InlineData("ABCDEF", "XBYDZ")]
    [InlineData("AAB", "ABA")]
    [InlineData("ABC", "CXYZAB")]
    public void Any_change_ends_up_with_the_new_copy(string from, string to)
    {
        var (list, _, _) = Make(from);
        Sync(list, to);
        Assert.Equal(to, Text(list));
    }
}
