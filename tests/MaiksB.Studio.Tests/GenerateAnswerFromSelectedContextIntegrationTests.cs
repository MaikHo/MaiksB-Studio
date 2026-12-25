using System.Runtime.CompilerServices;
using System.Text.Json;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class GenerateAnswerFromSelectedContextIntegrationTests
{
    private const string SelectedContent = "# Synthetic note\n\nCobalt supports the selected test claim.";
    private const string AdditionalContent = "# Synthetic extra\n\nCobalt supports a different unselected claim.";

    [Fact, Trait("Suite", "Integration")]
    public async Task SQLiteFtsSelectionFlowsThroughReopenToModelAndMapsItsVerifiedReference()
    {
        using var fixture = await CreateIndexedWorkspaceAsync();
        var selected = Assert.Single(fixture.Hits, hit => hit.RelativePath == "selected.md");
        var provider = new RecordingProvider();
        var approval = new AllowTransfer();
        var generate = CreateGenerator(provider, approval);

        var result = await generate.ExecuteAsync(fixture.Store, fixture.Store.Id, [selected], [fixture.Grant],
            provider.ProviderId, "synthetic-model", "What supports the selected claim?");

        Assert.Equal(SelectedAnswerStatus.Ready, result.Status);
        Assert.Equal("Synthetic answer", result.AnswerText);
        Assert.False(result.HasMissingEvidence);
        Assert.True(result.AnswerTextIsUnverified);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(1, approval.Calls);

        using var prompt = JsonDocument.Parse(Assert.IsType<string>(provider.LastPrompt));
        var offered = Assert.Single(prompt.RootElement.GetProperty("sources").EnumerateArray());
        Assert.Equal(SelectedContent, offered.GetProperty("content").GetString());
        Assert.DoesNotContain("different unselected claim", provider.LastPrompt, StringComparison.Ordinal);
        var reference = Assert.Single(result.References);
        Assert.Equal(fixture.Store.Id, reference.Provenance.WorkspaceId);
        Assert.Equal(fixture.Grant.SourceId, reference.Provenance.SourceId);
        Assert.Equal("selected.md", reference.Provenance.RelativePath);
        Assert.Equal(selected.Revision, reference.Provenance.Revision);
        Assert.Empty(result.UnmappedReferences);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task GrantRevokedAfterSqliteSearchNeverSendsSourceTextToModel()
    {
        using var fixture = await CreateIndexedWorkspaceAsync();
        var selected = Assert.Single(fixture.Hits, hit => hit.RelativePath == "selected.md");
        await fixture.Store.DisableSourceAsync(fixture.Grant.SourceId, CancellationToken.None);
        var provider = new RecordingProvider();
        var approval = new AllowTransfer();

        var result = await CreateGenerator(provider, approval).ExecuteAsync(fixture.Store, fixture.Store.Id,
            [selected], [fixture.Grant], provider.ProviderId, "synthetic-model", "What supports the claim?");

        Assert.Equal(SelectedAnswerStatus.Rejected, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Equal(0, provider.Calls);
        Assert.Equal(0, approval.Calls);
        Assert.Null(provider.LastPrompt);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task GrantRevokedDuringExplicitApprovalNeverSendsSourceTextToModel()
    {
        using var fixture = await CreateIndexedWorkspaceAsync();
        var selected = Assert.Single(fixture.Hits, hit => hit.RelativePath == "selected.md");
        var provider = new RecordingProvider();
        var approval = new RevokeAtTransferDecision(fixture.Store, fixture.Grant.SourceId);
        var result = await CreateGenerator(provider, approval).ExecuteAsync(fixture.Store, fixture.Store.Id,
            [selected], [fixture.Grant], provider.ProviderId, "synthetic-model", "What supports the claim?");
        Assert.Equal(SelectedAnswerStatus.TransferNotApproved, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Empty(result.References);
        Assert.Equal(1, approval.Calls);
        Assert.Equal(0, provider.Calls);
        Assert.Null(provider.LastPrompt);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task FileRevisionChangedAfterSqliteSearchNeverSendsSourceTextToModel()
    {
        using var fixture = await CreateIndexedWorkspaceAsync();
        var selected = Assert.Single(fixture.Hits, hit => hit.RelativePath == "selected.md");
        await File.WriteAllTextAsync(Path.Combine(fixture.SourceRoot, "selected.md"),
            "# Synthetic replacement\n\nChanged revision must remain outside the generator.");
        var provider = new RecordingProvider();
        var approval = new AllowTransfer();

        var result = await CreateGenerator(provider, approval).ExecuteAsync(fixture.Store, fixture.Store.Id,
            [selected], [fixture.Grant], provider.ProviderId, "synthetic-model", "What supports the claim?");

        Assert.Equal(SelectedAnswerStatus.Rejected, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Equal(0, provider.Calls);
        Assert.Equal(0, approval.Calls);
        Assert.Null(provider.LastPrompt);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task CancellationAtTransferDecisionAfterSqliteSearchNeverCallsModel()
    {
        using var fixture = await CreateIndexedWorkspaceAsync();
        var selected = Assert.Single(fixture.Hits, hit => hit.RelativePath == "selected.md");
        using var cancellation = new CancellationTokenSource();
        var provider = new RecordingProvider();
        var approval = new CancelAtTransferDecision(cancellation);

        var result = await CreateGenerator(provider, approval).ExecuteAsync(fixture.Store, fixture.Store.Id,
            [selected], [fixture.Grant], provider.ProviderId, "synthetic-model", "What supports the claim?",
            cancellation.Token);

        Assert.Equal(SelectedAnswerStatus.Cancelled, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Equal(1, approval.Calls);
        Assert.Equal(0, provider.Calls);
        Assert.Null(provider.LastPrompt);
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task SQLiteGrantRevokedDuringModelStreamSuppressesCompleteAnswer()
    {
        using var fixture = await CreateIndexedWorkspaceAsync();
        var provider = new RecordingProvider(async ct => await fixture.Store.DisableSourceAsync(fixture.Grant.SourceId, ct));
        var approval = new AllowTransfer();
        var selected = Assert.Single(fixture.Hits, hit => hit.RelativePath == "selected.md");
        var result = await CreateGenerator(provider, approval).ExecuteAsync(fixture.Store, fixture.Store.Id,
            [selected], [fixture.Grant], provider.ProviderId, "synthetic-model", "What supports the claim?");
        Assert.Equal(1, provider.Calls);
        Assert.Equal(1, approval.Calls);
        using var prompt = JsonDocument.Parse(provider.LastPrompt!);
        Assert.Equal(SelectedContent, prompt.RootElement.GetProperty("sources")[0].GetProperty("content").GetString());
        Assert.Empty(await WorkspaceTestGrantReader.ReadEnabledAsync(fixture.Store));
        Assert.Equal(SelectedAnswerStatus.ResultNotAuthorized, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Empty(result.References);
        Assert.Empty(result.UnmappedReferences);
    }

    private static async Task<IndexedWorkspace> CreateIndexedWorkspaceAsync()
    {
        var root = new TemporaryDirectory();
        try
        {
            var workspaceRoot = Path.Combine(root.Path, "workspace");
            var sourceRoot = Path.Combine(root.Path, "source");
            Directory.CreateDirectory(workspaceRoot);
            Directory.CreateDirectory(sourceRoot);
            await File.WriteAllTextAsync(Path.Combine(sourceRoot, "selected.md"), SelectedContent);
            await File.WriteAllTextAsync(Path.Combine(sourceRoot, "extra.md"), AdditionalContent);

            var workspaceId = WorkspaceId.Create();
            var store = await WorkspaceStore.OpenAsync(workspaceRoot, workspaceId);
            var imported = await new ImportMarkdownSource(new MarkdownSourceScanner()).ExecuteAsync(
                workspaceId.Value, workspaceRoot, sourceRoot, store, store);
            Assert.Equal(SourceImportDisposition.GrantCommittedIndexed, imported.Disposition);
            var grant = Assert.Single(await WorkspaceTestGrantReader.ReadEnabledAsync(store));

            var outcome = await new SearchDocuments().ExecuteAsync(store, workspaceId.Value, "cobalt", 10,
                [grant.SourceId]);
            var hits = Assert.IsType<SearchSucceeded>(outcome).Hits;
            Assert.Equal(2, hits.Count);
            return new IndexedWorkspace(root, sourceRoot, store, grant, hits);
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    private static GenerateAnswerFromSelectedContext CreateGenerator(RecordingProvider provider,
        ISelectedContextTransferApproval approval) => new(
        new BuildSelectedRetrievalContext(new OpenSearchHit(new MarkdownSourceScanner())),
        new StreamTextModelRequest(new TextModelProviderCatalog([provider])), approval);

    private sealed record IndexedWorkspace(TemporaryDirectory Root, string SourceRoot, WorkspaceStore Store,
        SourceGrant Grant, IReadOnlyList<SearchHit> Hits) : IDisposable
    {
        public void Dispose() => Root.Dispose();
    }

    private sealed class RecordingProvider(Func<CancellationToken, Task>? beforeCompletion = null) : ITextModelProvider
    {
        public string ProviderId => "synthetic-integration";
        public int Calls { get; private set; }
        public string? LastPrompt { get; private set; }

        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new TextModelProviderStatus(true, 1));

        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TextModel>>([new TextModel("synthetic-model", "Synthetic model")]);

        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            LastPrompt = prompt;
            using var parsed = JsonDocument.Parse(prompt);
            var key = parsed.RootElement.GetProperty("sources")[0].GetProperty("key").GetString();
            var response = JsonSerializer.Serialize(new { answer = "Synthetic answer", references = new[] { key } });
            yield return new TextModelTextDelta(response);
            if (beforeCompletion is not null) await beforeCompletion(cancellationToken);
            yield return new TextModelStreamCompleted();
            await Task.CompletedTask;
        }
    }

    private sealed class AllowTransfer : ISelectedContextTransferApproval
    {
        public int Calls { get; private set; }

        public ValueTask<SelectedContextTransferApprovalDecision> DecideAsync(
            SelectedContextTransferApprovalContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return ValueTask.FromResult(SelectedContextTransferApprovalDecision.Allow);
        }
    }

    private sealed class RevokeAtTransferDecision(WorkspaceStore store, string sourceId)
        : ISelectedContextTransferApproval
    {
        public int Calls { get; private set; }

        public async ValueTask<SelectedContextTransferApprovalDecision> DecideAsync(
            SelectedContextTransferApprovalContext context, CancellationToken cancellationToken)
        {
            Calls++;
            await store.DisableSourceAsync(sourceId, cancellationToken);
            return SelectedContextTransferApprovalDecision.Allow;
        }
    }

    private sealed class CancelAtTransferDecision(CancellationTokenSource cancellation)
        : ISelectedContextTransferApproval
    {
        public int Calls { get; private set; }

        public ValueTask<SelectedContextTransferApprovalDecision> DecideAsync(
            SelectedContextTransferApprovalContext context, CancellationToken cancellationToken)
        {
            Calls++;
            cancellation.Cancel();
            return ValueTask.FromResult(SelectedContextTransferApprovalDecision.Allow);
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            var createdPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(createdPath);
            var fullPath = System.IO.Path.GetFullPath(createdPath);
            var current = System.IO.Path.GetPathRoot(fullPath)!;
            foreach (var part in System.IO.Path.GetRelativePath(current, fullPath)
                         .Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = System.IO.Path.Combine(current, part);
                var info = new DirectoryInfo(current);
                if (info.Exists && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                    current = target.FullName;
            }
            Path = current;
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }
}
