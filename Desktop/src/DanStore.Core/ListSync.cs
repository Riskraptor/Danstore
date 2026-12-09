using System.Collections.ObjectModel;

namespace DanStore.Core;

/// <summary>
/// Brings a shown list up to date with a newer copy using as few changes as
/// it can: items that didn't change stay (their tiles aren't rebuilt and
/// nothing on screen moves), and new, gone, changed and moved items become
/// single inserts, removals, replacements and moves.
/// </summary>
public static class ListSync
{
    /// <param name="same">Whether a shown item already shows this source item exactly.</param>
    /// <param name="create">Makes the shown item for a source item.</param>
    /// <returns>How many changes were made.</returns>
    public static int SyncTo<TItem, TSource>(
        this ObservableCollection<TItem> target,
        IReadOnlyList<TSource> source,
        Func<TItem, TSource, bool> same,
        Func<TSource, TItem> create)
    {
        var changes = 0;
        for (var i = 0; i < source.Count; i++)
        {
            if (i < target.Count && same(target[i], source[i])) continue;
            changes++;
            var later = IndexOf(target, i + 1, source[i], same);
            if (later >= 0 && !Contains(source, i + 1, target[i], same))
            {
                // The shown item is gone and the wanted one is further down: drop the gone one.
                target.RemoveAt(i);
                i--;
            }
            else if (later >= 0)
            {
                target.Move(later, i);
            }
            else if (i < target.Count && !Contains(source, i + 1, target[i], same))
            {
                // The shown item is gone from the new copy: its place goes to the new one.
                target[i] = create(source[i]);
            }
            else
            {
                target.Insert(i, create(source[i]));
            }
        }
        while (target.Count > source.Count)
        {
            target.RemoveAt(target.Count - 1);
            changes++;
        }
        return changes;
    }

    private static int IndexOf<TItem, TSource>(ObservableCollection<TItem> target, int from, TSource item, Func<TItem, TSource, bool> same)
    {
        for (var j = from; j < target.Count; j++)
        {
            if (same(target[j], item)) return j;
        }
        return -1;
    }

    private static bool Contains<TItem, TSource>(IReadOnlyList<TSource> source, int from, TItem item, Func<TItem, TSource, bool> same)
    {
        for (var j = from; j < source.Count; j++)
        {
            if (same(item, source[j])) return true;
        }
        return false;
    }
}
