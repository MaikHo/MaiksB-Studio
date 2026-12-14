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
    private const string OtherSourceId = "fedcba9876543210fedcba9876543210";

    [Fact]
    public async Task CurrentGrantAndScopeAllowSyntheticResultToReachSink()
    {
        var fixture = new Fixture();
        var operation = fixture.StartEmbedding();

        await fixture.Provider.WaitUntilStartedAsync();
        fixture.Provider.ReturnLateResult();

        Assert.True(await operation);
        Assert.Single(fixture.Sink.Results);
        Assert.Equal(WorkspaceIdentity, fixture.Sink.Results[0].WorkspaceId.Value);
        Assert.Equal(SourceId, fixture.Sink.Results[0].SourceId);
    }

    [Fact]
    public async Task RevokedGrantInSameWorkspaceDiscardsLateProviderResult()
    {
        var fixture = new Fixture();
        var operation = fixture.StartEmbedding();

        await fixture.Provider.WaitUntilStartedAsync();
        fixture.Reader.SetGrants(new SourceGrant(SourceId, "/synthetic/root", false));
        fixture.Owner.AdvanceSourceEpoch(SourceId);
        fixture.Cancellation.Cancel();
        fixture.Provider.ReturnLateResult();

        Assert.False(await operation);
        Assert.Empty(fixture.Sink.Results);
        Assert.Equal(WorkspaceIdentity, fixture.Reader.WorkspaceId);
        Assert.Equal(1, fixture.Provider.ReturnedAfterCancellation);
    }

    [Fact]
    public async Task SourceGrantSwitchInSameWorkspaceDiscardsLateProviderResult()
    {
        var fixture = new Fixture();
        var operation = fixture.StartEmbedding();

        await fixture.Provider.WaitUntilStartedAsync();
        fixture.Reader.SetGrants(new SourceGrant(OtherSourceId, "/synthetic/other-root", true));
        fixture.Owner.AdvanceSourceEpoch(SourceId);
        fixture.Provider.ReturnLateResult();

        Assert.False(await operation);
        Assert.Empty(fixture.Sink.Results);
        Assert.Equal(WorkspaceIdentity, fixture.Reader.WorkspaceId);
        Assert.Equal(0, fixture.Provider.ReturnedAfterCancellation);
    }

    private sealed class Fixture
    {
        private const string SyntheticContent = "synthetic embedding text";
        private readonly int _capturedWorkspaceEpoch;
        private readonly int _capturedSourceEpoch;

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

        public async Task<bool> StartEmbedding()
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

        private static bool HasCurrentGrant(IReadOnlyList<SourceGrant> grants) => grants.Any(grant =>
            grant.IsEnabled && string.Equals(grant.SourceId, SourceId, StringComparison.Ordinal) &&
            string.Equals(grant.Root, "/synthetic/root", StringComparison.Ordinal));
    }

    private sealed class SyntheticGrantReader(string workspaceId, IReadOnlyList<SourceGrant> grants)
        : IWorkspaceSourceGrantReader
    {
        private IReadOnlyList<SourceGrant> _grants = grants;
        public string WorkspaceId { get; } = workspaceId;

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

        public Task WaitUntilStartedAsync() => _started.Task;

        public void ReturnLateResult() => _response.TrySetResult(new EmbeddingModelResponse("synthetic-model",
            [new float[] { 1f, 2f, 3f }]));
    }
}
