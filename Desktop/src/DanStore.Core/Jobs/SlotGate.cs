namespace DanStore.Core.Jobs;

/// <summary>
/// Lets a set number of downloads run at once, like a semaphore whose size
/// can change while it's in use: a bigger limit starts waiting jobs straight
/// away, a smaller one lets running jobs finish and holds back the next.
/// </summary>
internal sealed class SlotGate(int limit)
{
    private readonly object _lock = new();
    private readonly LinkedList<TaskCompletionSource> _waiting = new();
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

    public async Task WaitAsync(CancellationToken ct)
    {
        TaskCompletionSource ticket;
        LinkedListNode<TaskCompletionSource> node;
        lock (_lock)
        {
            ct.ThrowIfCancellationRequested();
            if (_inUse < _limit && _waiting.Count == 0)
            {
                _inUse++;
                return;
            }
            ticket = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            node = _waiting.AddLast(ticket);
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

    /// <summary>Hands free slots to the longest-waiting jobs (call holding the lock).</summary>
    private void Grant()
    {
        while (_inUse < _limit && _waiting.First is { } first)
        {
            _waiting.RemoveFirst();
            _inUse++;
            first.Value.TrySetResult();
        }
    }
}
