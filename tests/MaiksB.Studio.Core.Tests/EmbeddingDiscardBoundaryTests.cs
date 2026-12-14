using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

/// <summary>Characterizes the checks a future embedding consumer must perform before accepting a result.</summary>
public sealed class EmbeddingDiscardBoundaryTests
{
    private const string WorkspaceIdentity = "0123456789abcdef0123456789abcdef";
    private const string SourceId = "abcdef0123456789abcdef0123456789";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task CurrentGrantAndScopeAllowSyntheticResultToReachSink()
    {
        await using var fixture = new Fixture();
        var operation = fixture.StartEmbedding();

        await fixture.Provider.WaitUntilStartedAsync(TestTimeout);
        fixture.Provider.ReturnLateResult();

        Assert.True(await operation.WaitAsync(TestTimeout));
        Assert.Single(fixture.Sink.Results);
        Assert.Equal(WorkspaceIdentity, fixture.Sink.Results[0].WorkspaceId.Value);
        Assert.Equal(SourceId, fixture.Sink.Results[0].SourceId);
    }

    [Fact]
    public async Task CancellationDiscardsLateProviderResultBeforeConsumerChecks()
    {
        await using var fixture = new Fixture();
        var operation = fixture.StartEmbedding();

        await fixture.Provider.WaitUntilStartedAsync(TestTimeout);
        fixture.Cancellation.Cancel();
        fixture.Provider.ReturnLateResult();

        Assert.False(await operation.WaitAsync(TestTimeout));
        Assert.Empty(fixture.Sink.Results);
        Assert.Equal(WorkspaceIdentity, fixture.Reader.WorkspaceId);
        Assert.Equal(1, fixture.Provider.ReturnedAfterCancellation);
    }

    [Fact]
    public async Task DisabledGrantDiscardsLateResultWithoutChangingWorkspaceSourceRootOrEpoch()
    {
        await using var fixture = new Fixture();
        var operation = fixture.StartEmbedding();
        var capturedSourceEpoch = fixture.Owner.SourceEpoch(SourceId);

        await fixture.Provider.WaitUntilStartedAsync(TestTimeout);
        fixture.Reader.SetGrants(new SourceGrant(SourceId, "/synthetic/root", false));
        fixture.Provider.ReturnLateResult();

        Assert.False(await operation.WaitAsync(TestTimeout));
        Assert.Empty(fixture.Sink.Results);
        Assert.Equal(WorkspaceIdentity, fixture.Reader.WorkspaceId);
        Assert.Equal(SourceId, Assert.Single(fixture.Reader.CurrentGrants).SourceId);
        Assert.Equal("/synthetic/root", fixture.Reader.CurrentGrants[0].Root);
        Assert.Equal(capturedSourceEpoch, fixture.Owner.SourceEpoch(SourceId));
        Assert.False(fixture.Cancellation.IsCancellationRequested);
        Assert.Equal(0, fixture.Provider.ReturnedAfterCancellation);
    }

    [Fact]
    public async Task ChangedSourceEpochDiscardsLateResultWithoutChangingValidGrant()
    {
        await using var fixture = new Fixture();
        var operation = fixture.StartEmbedding();
        var capturedSourceEpoch = fixture.Owner.SourceEpoch(SourceId);

        await fixture.Provider.WaitUntilStartedAsync(TestTimeout);
        fixture.Owner.AdvanceSourceEpoch(SourceId);
        fixture.Provider.ReturnLateResult();

        Assert.False(await operation.WaitAsync(TestTimeout));
        Assert.Empty(fixture.Sink.Results);
        Assert.Equal(WorkspaceIdentity, fixture.Reader.WorkspaceId);
        Assert.Equal(new SourceGrant(SourceId, "/synthetic/root", true),
            Assert.Single(fixture.Reader.CurrentGrants));
        Assert.NotEqual(capturedSourceEpoch, fixture.Owner.SourceEpoch(SourceId));
        Assert.False(fixture.Cancellation.IsCancellationRequested);
        Assert.Equal(0, fixture.Provider.ReturnedAfterCancellation);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private const string SyntheticContent = "synthetic embedding text";
        private readonly int _capturedWorkspaceEpoch;
        private readonly int _capturedSourceEpoch;
        private Task<bool>? _operation;

        public Fixture()
        {
            Reader = new SyntheticGrantReader(WorkspaceIdentity, [new SourceGrant(SourceId, "/synthetic/root", true)]);
            Owner = new SyntheticOwner(Reader);
            Provider = new DelayedProvider();
            Cancellation = new CancellationTokenSource();
            Sink = new SyntheticSink();
            _capturedWorkspaceEpoch = Owner.WorkspaceEpoch;
            _capturedSourceEpoch = Owner.SourceEpoch(SourceId);
        }

        public SyntheticGrantReader Reader { get; }
        public SyntheticOwner Owner { get; }
        public DelayedProvider Provider { get; }
        public CancellationTokenSource Cancellation { get; }
        public SyntheticSink Sink { get; }

        public Task<bool> StartEmbedding() => _operation = RunEmbeddingAsync();

        private async Task<bool> RunEmbeddingAsync()
        {
            DocumentEmbeddingResult result;
            try
            {
                result = await new EmbedDocument(Provider).ExecuteAsync(WorkspaceId.Parse(WorkspaceIdentity), SourceId,
                    SyntheticContent, "synthetic-model", "fixture-revision-7", Cancellation.Token);
            }
            catch (OperationCanceledException) when (Cancellation.IsCancellationRequested)
            {
                return false;
            }

            // The test-only consumer rechecks the captured owner/scope and current grant before sink acceptance.
            if (Cancellation.IsCancellationRequested || Owner.WorkspaceEpoch != _capturedWorkspaceEpoch ||
                Owner.SourceEpoch(SourceId) != _capturedSourceEpoch ||
                !ReferenceEquals(Owner.Reader, Reader) ||
                !HasCurrentGrant(await Reader.ReadSourceGrantsAsync(WorkspaceIdentity, CancellationToken.None)))
                return false;

            Sink.Accept(result);
            return true;
        }

        public async ValueTask DisposeAsync()
        {
            Cancellation.Cancel();
            Provider.ReturnLateResult();
            if (_operation is not null)
            {
                try
                {
                    await _operation.WaitAsync(TestTimeout);
                }
                catch (Exception)
                {
                    // Observe errors and guarantee the controlled fake does not remain blocked after a failed assertion.
                }
            }
            Cancellation.Dispose();
        }

        private static bool HasCurrentGrant(IReadOnlyList<SourceGrant> grants) => grants.Any(grant =>
            grant.IsEnabled && string.Equals(grant.SourceId, SourceId, StringComparison.Ordinal) &&
            string.Equals(grant.Root, "/synthetic/root", StringComparison.Ordinal));
    }

    private sealed class SyntheticGrantReader(string workspaceId, IReadOnlyList<SourceGrant> grants)
        : IWorkspaceSourceGrantReader
    {
        private IReadOnlyList<SourceGrant> _grants = grants;
        public string WorkspaceId { get; } = workspaceId;
        public IReadOnlyList<SourceGrant> CurrentGrants => _grants;

        public void SetGrants(params SourceGrant[] grants) => _grants = grants;

        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(workspaceId, WorkspaceId, StringComparison.Ordinal))
                throw new InvalidOperationException("Synthetic workspace mismatch.");
            return Task.FromResult(_grants);
        }
    }

    private sealed class SyntheticOwner(SyntheticGrantReader reader)
    {
        private readonly Dictionary<string, int> _sourceEpochs = new(StringComparer.Ordinal) { [SourceId] = 1 };
        public SyntheticGrantReader Reader { get; } = reader;
        public int WorkspaceEpoch { get; private set; } = 1;
        public int SourceEpoch(string sourceId) => _sourceEpochs.GetValueOrDefault(sourceId);
        public void AdvanceSourceEpoch(string sourceId) => _sourceEpochs[sourceId] = SourceEpoch(sourceId) + 1;
    }

    private sealed class SyntheticSink
    {
        public List<DocumentEmbeddingResult> Results { get; } = [];
        public void Accept(DocumentEmbeddingResult result) => Results.Add(result);
    }

    private sealed class DelayedProvider : ILocalEmbeddingProvider
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<EmbeddingModelResponse> _response =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _returnedAfterCancellation;

        public int ReturnedAfterCancellation => Volatile.Read(ref _returnedAfterCancellation);

        public async Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request,
            CancellationToken cancellationToken)
        {
            _started.TrySetResult();
            var response = await _response.Task.ConfigureAwait(false); // Deliberately ignores cancellation.
            if (cancellationToken.IsCancellationRequested) Interlocked.Increment(ref _returnedAfterCancellation);
            return response;
        }

        public Task WaitUntilStartedAsync(TimeSpan timeout) => _started.Task.WaitAsync(timeout);

        public void ReturnLateResult() => _response.TrySetResult(new EmbeddingModelResponse("synthetic-model",
            [new float[] { 1f, 2f, 3f }]));
    }
}
