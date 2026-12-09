namespace DanStore.Tests;

/// <summary>
/// Tests that check how long something takes, with timeouts of a few hundred
/// milliseconds. They run on their own once the other tests are done, so the
/// big downloads and bundles those write (and a CI machine's virus scanner
/// checking them) can't stretch the times measured here. Their limits stay
/// as they are.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingCollection
{
    public const string Name = "Timing";
}
