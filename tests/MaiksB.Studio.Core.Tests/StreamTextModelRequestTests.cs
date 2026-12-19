using MaiksB.Studio.Core.Models;

namespace MaiksB.Studio.Core.Tests;

public sealed class StreamTextModelRequestTests
{
    [Fact]
    public async Task ExplicitSelectionStreamsDeltasAndRequiresProviderTerminalSuccess()
    {
        var provider = new SyntheticProvider("local", new TextModelTextDelta("hello "),
            new TextModelTextDelta("world"), new TextModelStreamCompleted());

        var events = await Collect(new StreamTextModelRequest(new TextModelProviderCatalog([provider]))
            .ExecuteAsync("local", "model-a", "explicit prompt"));

        Assert.Equal(new TextModelRequestEvent[]
        {
            new TextModelRequestStreamEvent(new TextModelTextDelta("hello ")),
            new TextModelRequestStreamEvent(new TextModelTextDelta("world")),
            new TextModelRequestStreamEvent(new TextModelStreamCompleted())
        }, events);
        Assert.Equal(("model-a", "explicit prompt"), provider.LastRequest);
    }

    [Fact]
    public async Task MissingSelectionOrOversizedPromptIsRejectedWithoutCallingProvider()
    {
        var provider = new SyntheticProvider("local", new TextModelStreamCompleted());
        var request = new StreamTextModelRequest(new TextModelProviderCatalog([provider]));

        Assert.IsType<TextModelRequestRejected>(Assert.Single(await Collect(request.ExecuteAsync("missing", "m", "p"))));
        Assert.IsType<TextModelRequestRejected>(Assert.Single(await Collect(request.ExecuteAsync("local", " ", "p"))));
        Assert.IsType<TextModelRequestRejected>(Assert.Single(await Collect(request.ExecuteAsync("local", "m",
            new string('x', StreamTextModelRequest.MaximumPromptUtf8Bytes + 1)))));
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task EndOfStreamWithoutSuccessIsNotReportedAsCompletion()
    {
        var provider = new SyntheticProvider("local", new TextModelTextDelta("partial"));

        var events = await Collect(new StreamTextModelRequest(new TextModelProviderCatalog([provider]))
            .ExecuteAsync("local", "model-a", "prompt"));

        Assert.Equal(new TextModelRequestEvent[]
        {
            new TextModelRequestStreamEvent(new TextModelTextDelta("partial")), new TextModelRequestEndedEarly()
        }, events);
    }

    [Fact]
    public async Task ProviderFailureExposesOnlySafeCategory()
    {
        var provider = new SyntheticProvider("local", failure: new TextModelProviderException(TextModelProviderErrorKind.RequestRejected));

        var outcome = Assert.IsType<TextModelRequestFailed>(Assert.Single(await Collect(
            new StreamTextModelRequest(new TextModelProviderCatalog([provider])).ExecuteAsync("local", "m", "secret prompt"))));

        Assert.Equal(TextModelProviderErrorKind.RequestRejected, outcome.Kind);
        Assert.DoesNotContain("secret", outcome.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ThrowingCurrentGetterBecomesSafeFailureAndStillDisposesEnumerator()
    {
        var provider = new CurrentThrowingProvider();

        var outcome = Assert.IsType<TextModelRequestFailed>(Assert.Single(await Collect(
            new StreamTextModelRequest(new TextModelProviderCatalog([provider])).ExecuteAsync("local", "m", "prompt"))));

        Assert.Equal(TextModelProviderErrorKind.InvalidResponse, outcome.Kind);
        Assert.DoesNotContain("sensitive-current-error", outcome.ToString(), StringComparison.Ordinal);
        Assert.True(provider.Stream.IsDisposed);
    }

    [Fact]
    public async Task CancellationTakesPrecedenceWhenCurrentGetterAlsoThrows()
    {
        using var cancellation = new CancellationTokenSource();
        var provider = new CurrentThrowingProvider(cancellation.Cancel);

        Assert.IsType<TextModelRequestCancelled>(Assert.Single(await Collect(
            new StreamTextModelRequest(new TextModelProviderCatalog([provider]))
                .ExecuteAsync("local", "m", "prompt", cancellation.Token))));

        Assert.True(provider.Stream.IsDisposed);
    }

    [Fact]
    public async Task CancellationAndResponseLimitAreTerminalNonSuccessOutcomes()
    {
        var cancellationProvider = new SyntheticProvider("local", waitForCancellation: true);
        using var cancellation = new CancellationTokenSource();
        var pending = Collect(new StreamTextModelRequest(new TextModelProviderCatalog([cancellationProvider]))
            .ExecuteAsync("local", "m", "prompt", cancellation.Token));
        await cancellationProvider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        Assert.IsType<TextModelRequestCancelled>(Assert.Single(await pending));

        var limitedProvider = new SyntheticProvider("local",
            new TextModelTextDelta(new string('x', StreamTextModelRequest.MaximumResponseUtf8Bytes + 1)),
            new TextModelStreamCompleted());
        var limited = await Collect(new StreamTextModelRequest(new TextModelProviderCatalog([limitedProvider]))
            .ExecuteAsync("local", "m", "prompt"));
        Assert.IsType<TextModelRequestFailed>(Assert.Single(limited));
        Assert.Equal(TextModelProviderErrorKind.ResponseLimitExceeded,
            Assert.IsType<TextModelRequestFailed>(limited[0]).Kind);
    }

    private static async Task<IReadOnlyList<TextModelRequestEvent>> Collect(IAsyncEnumerable<TextModelRequestEvent> stream)
    {
        var events = new List<TextModelRequestEvent>();
        await foreach (var item in stream) events.Add(item);
        return events;
    }

    private sealed class SyntheticProvider(string providerId, params TextModelStreamEvent[] events) : ITextModelProvider
    {
        private readonly IReadOnlyList<TextModelStreamEvent> _events = events;
        public SyntheticProvider(string providerId, Exception failure) : this(providerId) => Failure = failure;
        public SyntheticProvider(string providerId, bool waitForCancellation) : this(providerId) => WaitForCancellation = waitForCancellation;
        public string ProviderId { get; } = providerId;
        public Exception? Failure { get; }
        public bool WaitForCancellation { get; }
        public int Calls { get; private set; }
        public (string ModelId, string Prompt)? LastRequest { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new TextModelProviderStatus(true, 1));
        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TextModel>>([new TextModel("m", "Synthetic")]);

        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Calls++;
            LastRequest = (modelId, prompt);
            if (WaitForCancellation)
            {
                Started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            if (Failure is not null) throw Failure;
            foreach (var item in _events)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }
        }
    }

    private sealed class CurrentThrowingProvider : ITextModelProvider
    {
        public string ProviderId => "local";
        public ThrowingCurrentStream Stream { get; }
        public CurrentThrowingProvider(Action? beforeThrow = null) => Stream = new ThrowingCurrentStream(beforeThrow);
        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new TextModelProviderStatus(true, 1));
        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TextModel>>([new TextModel("m", "Synthetic")]);
        public IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            CancellationToken cancellationToken) => Stream;
    }

    private sealed class ThrowingCurrentStream(Action? beforeThrow) : IAsyncEnumerable<TextModelStreamEvent>, IAsyncEnumerator<TextModelStreamEvent>
    {
        public bool IsDisposed { get; private set; }
        public TextModelStreamEvent Current
        {
            get
            {
                beforeThrow?.Invoke();
                throw new InvalidOperationException("sensitive-current-error");
            }
        }
        public IAsyncEnumerator<TextModelStreamEvent> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;
        public ValueTask<bool> MoveNextAsync() => ValueTask.FromResult(true);
        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
