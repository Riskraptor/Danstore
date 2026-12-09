namespace DanStore.Core.Jobs;

/// <summary>
/// Lets a set number of downloads run at once, like a semaphore whose size
/// can change while it's in use: a bigger limit starts waiting jobs straight
/// away, a smaller one lets running jobs finish and holds back the next.
/// A free slot goes to the waiter with the lowest place in the line (see
/// <see cref="InstallJob.QueuePosition"/>), so moving a download up the
/// Downloads page decides what starts next; equal places, first come first.
/// </summary>
internal sealed class SlotGate(int limit)
{
    private sealed record Waiter(TaskCompletionSource Ticket, Func<int>? Place);

    private readonly object _lock = new();
    private readonly LinkedList<Waiter> _waiting = new();
    private int _limit = Math.Max(1, limit);
    private int _inUse;

    public int Limit
    {
        get { lock (_lock) return _limit; }
        set
        {
            lock (_lock)
            {
                _limit = Math.Max(1, value);
                Grant();
            }
        }
    }

    public int InUse
    {
        get { lock (_lock) return _inUse; }
    }

    /// <summary>Takes a slot if one is free and nobody is waiting for it; never waits.</summary>
    public bool TryTake()
    {
        lock (_lock)
        {
            if (_inUse >= _limit || _waiting.Count > 0) return false;
            _inUse++;
            return true;
        }
    }

    /// <param name="place">The waiter's place in the line, read each time a slot frees up (it can change while waiting); none goes last.</param>
    public async Task WaitAsync(CancellationToken ct, Func<int>? place = null)
    {
        TaskCompletionSource ticket;
        LinkedListNode<Waiter> node;
        lock (_lock)
        {
            ct.ThrowIfCancellationRequested();
            if (_inUse < _limit && _waiting.Count == 0)
            {
                _inUse++;
                return;
            }
            ticket = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            node = _waiting.AddLast(new Waiter(ticket, place));
        }
        using (ct.Register(() =>
               {
                   lock (_lock)
                   {
                       // Still waiting (not handed a slot yet): leave the line.
                       if (node.List is null) return;
                       _waiting.Remove(node);
                       ticket.TrySetCanceled(ct);
                   }
               }))
        {
            await ticket.Task.ConfigureAwait(false);
        }
    }

    public void Release()
    {
        lock (_lock)
        {
            if (_inUse > 0) _inUse--;
            Grant();
        }
    }

    /// <summary>Hands free slots to the waiters first in line (call holding the lock).</summary>
    private void Grant()
    {
        while (_inUse < _limit && Next() is { } next)
        {
            _waiting.Remove(next);
            _inUse++;
            next.Value.Ticket.TrySetResult();
        }
    }

    /// <summary>The waiter with the lowest place; of equal places, the one waiting longest.</summary>
    private LinkedListNode<Waiter>? Next()
    {
        LinkedListNode<Waiter>? best = null;
        for (var node = _waiting.First; node is not null; node = node.Next)
        {
            if (best is null || PlaceOf(node) < PlaceOf(best)) best = node;
        }
        return best;
    }

    private static int PlaceOf(LinkedListNode<Waiter> node) => node.Value.Place?.Invoke() ?? int.MaxValue;
}
