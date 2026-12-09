using Avalonia.Input;
using DanStore.App.ViewModels;
using DanStore.Core.Store;

namespace DanStore.UiTests;

/// <summary>Search as you type: the pause, cancelling stale requests, and the keys.</summary>
public sealed class SuggestionsTests
{
    private static readonly Suggestions Answer = new(
        [
            new SuggestedApp("9NKSQGP7F2NH", "WhatsApp", "https://x/wa.png", "App", ProductKind.App),
            new SuggestedApp("9WZDNCRFJ3TJ", "Netflix", "https://x/nf.png", "App", ProductKind.App),
        ],
        ["whatsapp desktop", "wha"]);

    /// <summary>A pause the test ends by hand, one per keystroke.</summary>
    private sealed class Pauses
    {
        public List<(TimeSpan Length, CancellationToken Token, TaskCompletionSource Done)> All { get; } = [];

        public Task Wait(TimeSpan length, CancellationToken ct)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => done.TrySetCanceled(ct));
            lock (All) All.Add((length, ct, done));
            return done.Task;
        }

        public void End(int index) => All[index].Done.TrySetResult();
    }

    private sealed class Store
    {
        public List<(string Text, CancellationToken Token, TaskCompletionSource<Suggestions> Answer)> Asked { get; } = [];
        public bool AnswerAtOnce { get; init; } = true;

        public Task<Suggestions> Suggest(string text, CancellationToken ct)
        {
            var answer = new TaskCompletionSource<Suggestions>(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => answer.TrySetCanceled(ct));
            lock (Asked) Asked.Add((text, ct, answer));
            if (AnswerAtOnce) answer.TrySetResult(Answer);
            return answer.Task;
        }
    }

    private static async Task Eventually(Func<bool> condition,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Still waiting for: " + what);
            await Task.Delay(5);
        }
    }

    private static (SuggestionsViewModel Vm, Pauses Pauses, Store Store, List<string> Opened, List<string> Searched, List<string> Highlighted) Make(bool answerAtOnce = true)
    {
        var pauses = new Pauses();
        var store = new Store { AnswerAtOnce = answerAtOnce };
        var opened = new List<string>();
        var searched = new List<string>();
        var highlighted = new List<string>();
        var vm = new SuggestionsViewModel(store.Suggest, app => opened.Add(app.ProductId), searched.Add, pauses.Wait, app => highlighted.Add(app.ProductId));
        return (vm, pauses, store, opened, searched, highlighted);
    }

    private static async Task<(SuggestionsViewModel Vm, List<string> Opened, List<string> Searched, List<string> Highlighted)> Shown()
    {
        var (vm, pauses, _, opened, searched, highlighted) = Make();
        vm.TextChanged("wha");
        pauses.End(0);
        await Eventually(() => vm.IsOpen);
        return (vm, opened, searched, highlighted);
    }

    [Fact]
    public void The_pause_is_between_200_and_250_ms() =>
        Assert.InRange(SuggestionsViewModel.DefaultPause.TotalMilliseconds, 200, 250);

    [Fact]
    public async Task Typing_waits_for_a_pause_and_asks_only_for_the_latest_text()
    {
        var (vm, pauses, store, _, _, _) = Make();

        vm.TextChanged("w");
        vm.TextChanged("wh");
        vm.TextChanged("wha");

        Assert.Equal(3, pauses.All.Count);
        Assert.All(pauses.All, p => Assert.Equal(SuggestionsViewModel.DefaultPause, p.Length));
        Assert.True(pauses.All[0].Token.IsCancellationRequested);
        Assert.True(pauses.All[1].Token.IsCancellationRequested);
        Assert.False(pauses.All[2].Token.IsCancellationRequested);
        Assert.Empty(store.Asked);

        pauses.End(2);
        await Eventually(() => vm.IsOpen);
        Assert.Equal("wha", Assert.Single(store.Asked).Text);
        Assert.Equal(1, vm.Requests);
        // Two apps, then the terms other than what is already typed.
        Assert.Equal(["WhatsApp", "Netflix", "whatsapp desktop"], vm.Items.Select(i => i.Title));
        Assert.Equal(-1, vm.HighlightedIndex);
    }

    [Fact]
    public async Task A_request_on_its_way_is_cancelled_by_the_next_keystroke_and_its_answer_ignored()
    {
        var (vm, pauses, store, _, _, _) = Make(answerAtOnce: false);

        vm.TextChanged("wh");
        pauses.End(0);
        await Eventually(() => store.Asked.Count == 1);
        var first = store.Asked[0];

        vm.TextChanged("wha");
        Assert.True(first.Token.IsCancellationRequested);

        // Even if the old answer turns up anyway, it isn't shown.
        first.Answer.TrySetResult(new Suggestions([new SuggestedApp("9OLD", "Old", null, null, ProductKind.App)], []));
        await Task.Delay(30);
        Assert.False(vm.IsOpen);

        pauses.End(1);
        await Eventually(() => store.Asked.Count == 2);
        store.Asked[1].Answer.TrySetResult(Answer);
        await Eventually(() => vm.IsOpen);
        Assert.DoesNotContain(vm.Items, i => i.Title == "Old");
    }

    [Fact]
    public void Clearing_the_box_closes_the_list_and_cancels_the_wait()
    {
        var (vm, pauses, store, _, _, _) = Make();
        vm.TextChanged("wh");
        vm.TextChanged("  ");
        Assert.True(pauses.All[0].Token.IsCancellationRequested);
        Assert.Single(pauses.All);
        Assert.False(vm.IsOpen);
        Assert.Empty(store.Asked);
    }

    [Theory]
    [InlineData("9NKSQGP7F2NH")]
    [InlineData("https://apps.microsoft.com/detail/9nksqgp7f2nh")]
    public void Links_and_product_ids_open_directly_so_nothing_is_suggested(string text)
    {
        var (vm, pauses, _, _, _, _) = Make();
        vm.TextChanged(text);
        Assert.Empty(pauses.All);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public async Task Arrows_move_through_the_list_and_wrap_back_to_the_text()
    {
        var (vm, _, _, highlighted) = await Shown();

        Assert.True(vm.HandleKey(Key.Down));
        Assert.Equal(0, vm.HighlightedIndex);
        Assert.True(vm.Items[0].IsHighlighted);
        Assert.True(vm.HandleKey(Key.Down));
        Assert.Equal(1, vm.HighlightedIndex);
        Assert.False(vm.Items[0].IsHighlighted);
        Assert.True(vm.HandleKey(Key.Down));
        Assert.Equal(2, vm.HighlightedIndex);
        Assert.True(vm.HandleKey(Key.Down));
        Assert.Equal(-1, vm.HighlightedIndex); // back to what was typed
        Assert.True(vm.HandleKey(Key.Up));
        Assert.Equal(2, vm.HighlightedIndex);
        Assert.True(vm.HandleKey(Key.Up));
        Assert.Equal(1, vm.HighlightedIndex);

        // Highlighted apps have their pages fetched ahead; search terms don't.
        Assert.Equal(["9NKSQGP7F2NH", "9WZDNCRFJ3TJ", "9WZDNCRFJ3TJ"], highlighted);
    }

    [Fact]
    public async Task Enter_opens_the_highlighted_app()
    {
        var (vm, opened, searched, _) = await Shown();
        vm.HandleKey(Key.Down);
        vm.HandleKey(Key.Down);
        Assert.True(vm.HandleKey(Key.Enter));
        Assert.Equal(["9WZDNCRFJ3TJ"], opened);
        Assert.Empty(searched);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public async Task Enter_on_a_term_searches_for_it()
    {
        var (vm, opened, searched, _) = await Shown();
        vm.HandleKey(Key.Up); // from the text, Up goes to the last line
        Assert.True(vm.HandleKey(Key.Enter));
        Assert.Equal(["whatsapp desktop"], searched);
        Assert.Empty(opened);
    }

    [Fact]
    public async Task Enter_with_nothing_highlighted_is_left_to_the_box_to_search()
    {
        var (vm, opened, searched, _) = await Shown();
        Assert.False(vm.HandleKey(Key.Enter));
        Assert.False(vm.IsOpen);
        Assert.Empty(opened);
        Assert.Empty(searched);
    }

    [Fact]
    public async Task Escape_closes_the_list_and_is_left_alone_when_closed()
    {
        var (vm, _, _, _) = await Shown();
        Assert.True(vm.HandleKey(Key.Escape));
        Assert.False(vm.IsOpen);
        Assert.False(vm.HandleKey(Key.Escape));
        Assert.False(vm.HandleKey(Key.Down));
    }

    [Fact]
    public async Task Clicking_a_line_opens_it()
    {
        var (vm, opened, _, _) = await Shown();
        vm.Items[1].ActivateCommand.Execute(null);
        Assert.Equal(["9WZDNCRFJ3TJ"], opened);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public async Task A_failed_request_closes_the_list_quietly()
    {
        var pauses = new Pauses();
        var vm = new SuggestionsViewModel((_, _) => Task.FromException<Suggestions>(new HttpRequestException("offline")), _ => { }, _ => { }, pauses.Wait);
        vm.TextChanged("wha");
        pauses.End(0);
        await Eventually(() => vm.Requests == 1);
        await Task.Delay(30);
        Assert.False(vm.IsOpen);
        Assert.Empty(vm.Items);
    }
}
