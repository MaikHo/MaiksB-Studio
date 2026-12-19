using System.Text.Json;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Models;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class SelectedContextLocalAdapterTransportIntegrationTests
{
    private const string SelectedContent = "# Synthetic selected note\n\nSelectedOnlyMarker: cobalt supports the selected test claim.";
    private const string UnselectedContent = "# Synthetic unselected note\n\nUnselectedOnlyMarker: cobalt supports a different claim.";
    private static readonly LocalModelProviderProfile Profile = new(
        new Uri("http://127.0.0.1:18473/"), TimeSpan.FromSeconds(2));

    [Theory]
    [InlineData("ollama")]
    [InlineData("lm-studio")]
    [Trait("Suite", "Integration")]
    public async Task SelectedSqliteFtsContextReachesOnlyChosenLoopbackInferenceRequest(string adapter)
    {
        using var fixture = await CreateIndexedWorkspaceAsync();
        var selected = Assert.Single(fixture.Hits, hit => hit.RelativePath == "selected.md");
        var requests = new List<ObservedRequest>();
        var handler = CreateHandler(adapter, requests);
        var (provider, lifetime) = CreateProvider(adapter, handler);
        using (lifetime)
        {
            // Listing is the explicit, prompt-free model-choice step; generation still receives this exact ID.
            var models = await provider.ListModelsAsync(CancellationToken.None);
            Assert.Contains(models, model => model.Id == "synthetic-model");

            var approval = new AllowTransfer();
            var result = await CreateGenerator(provider, approval).ExecuteAsync(fixture.Store, fixture.Store.Id,
                [selected], [fixture.Grant], provider.ProviderId, "synthetic-model",
                "What supports the selected claim?");

            Assert.Equal(SelectedAnswerStatus.Ready, result.Status);
            Assert.Equal("Synthetic adapter answer", result.AnswerText);
            Assert.True(result.AnswerTextIsUnverified);
            Assert.False(result.HasMissingEvidence);
            Assert.Empty(result.UnmappedReferences);
            Assert.Equal(1, approval.Calls);
            Assert.Equal(provider.ProviderId, approval.Context!.ProviderId);
            Assert.Equal("synthetic-model", approval.Context.ModelId);
            var approvedSource = Assert.Single(approval.Context.Sources);
            Assert.Equal(fixture.Store.Id, approval.Context.WorkspaceId);
            Assert.Equal(fixture.Grant.SourceId, approvedSource.SourceId);
            Assert.Equal("selected.md", approvedSource.RelativePath);
            Assert.Equal(selected.Revision, approvedSource.Revision);

            var metadata = requests.Where(request => IsMetadataRoute(adapter, request.Path)).ToArray();
            Assert.Equal(adapter == "ollama" ? 4 : 1, metadata.Length);
            Assert.All(metadata, request =>
            {
                AssertLoopbackTarget(request);
                Assert.DoesNotContain(SelectedContent, request.Body, StringComparison.Ordinal);
                Assert.DoesNotContain(UnselectedContent, request.Body, StringComparison.Ordinal);
                Assert.DoesNotContain("SelectedOnlyMarker", request.Body, StringComparison.Ordinal);
                Assert.DoesNotContain("UnselectedOnlyMarker", request.Body, StringComparison.Ordinal);
            });
            if (adapter == "ollama")
            {
                Assert.Equal(2, metadata.Count(request => request.Path == "/api/tags" && request.Method == "GET"));
                Assert.Equal(2, metadata.Count(request => request.Path == "/api/show" && request.Method == "POST"));
                Assert.All(metadata.Where(request => request.Path == "/api/show"), request =>
                {
                    Assert.DoesNotContain("prompt", request.Body, StringComparison.OrdinalIgnoreCase);
                    using var showRequest = JsonDocument.Parse(request.Body);
                    Assert.Equal("synthetic-model", showRequest.RootElement.GetProperty("model").GetString());
                });
            }
            else
            {
                Assert.Equal(1, metadata.Count(request => request.Path == "/api/v1/models" && request.Method == "GET"));
            }

            var inference = Assert.Single(requests, request => IsInferenceRoute(adapter, request.Path));
            AssertLoopbackTarget(inference);
            Assert.Equal("POST", inference.Method);
            using var inferenceRequest = JsonDocument.Parse(inference.Body);
            Assert.Equal("synthetic-model", inferenceRequest.RootElement.GetProperty("model").GetString());
            var serializedPrompt = ReadSerializedPrompt(adapter, inference.Body);
            using var prompt = JsonDocument.Parse(serializedPrompt);
            var offered = Assert.Single(prompt.RootElement.GetProperty("sources").EnumerateArray());
            Assert.Equal(SelectedContent, offered.GetProperty("content").GetString());
            Assert.DoesNotContain("UnselectedOnlyMarker", serializedPrompt, StringComparison.Ordinal);
            Assert.DoesNotContain("different claim", serializedPrompt, StringComparison.Ordinal);

            // The key is read from the exact serialized request above; this assertion binds the returned reference to it.
            var sentKey = offered.GetProperty("key").GetString();
            var reference = Assert.Single(result.References);
            Assert.Equal(sentKey, reference.Key);
            Assert.Equal(fixture.Store.Id, reference.Provenance.WorkspaceId);
            Assert.Equal(fixture.Grant.SourceId, reference.Provenance.SourceId);
            Assert.Equal("selected.md", reference.Provenance.RelativePath);
            Assert.Equal(selected.Revision, reference.Provenance.Revision);
            Assert.All(requests, AssertLoopbackTarget);
        }
    }

    [Theory]
    [InlineData("ollama")]
    [InlineData("lm-studio")]
    [Trait("Suite", "Integration")]
    public async Task RevokedSqliteGrantNeverReachesAdapterTransport(string adapter)
    {
        using var fixture = await CreateIndexedWorkspaceAsync();
        var selected = Assert.Single(fixture.Hits, hit => hit.RelativePath == "selected.md");
        await fixture.Store.DisableSourceAsync(fixture.Grant.SourceId, CancellationToken.None);
        var requests = new List<ObservedRequest>();
        var (provider, lifetime) = CreateProvider(adapter, CreateHandler(adapter, requests));
        using (lifetime)
        {
            var approval = new AllowTransfer();
            var result = await CreateGenerator(provider, approval).ExecuteAsync(fixture.Store, fixture.Store.Id,
                [selected], [fixture.Grant], provider.ProviderId, "synthetic-model", "Question?");

            Assert.Equal(SelectedAnswerStatus.Rejected, result.Status);
            Assert.Null(result.AnswerText);
            Assert.Empty(result.References);
            Assert.Equal(0, approval.Calls);
            Assert.Empty(requests);
        }
    }

    [Theory]
    [InlineData("ollama")]
    [InlineData("lm-studio")]
    [Trait("Suite", "Integration")]
    public async Task LateTransferDenialNeverInvokesAdapterTransport(string adapter)
    {
        using var fixture = await CreateIndexedWorkspaceAsync();
        var selected = Assert.Single(fixture.Hits, hit => hit.RelativePath == "selected.md");
        var requests = new List<ObservedRequest>();
        var (provider, lifetime) = CreateProvider(adapter, CreateHandler(adapter, requests));
        using (lifetime)
        {
            var approval = new DenyTransfer();
            var result = await CreateGenerator(provider, approval).ExecuteAsync(fixture.Store, fixture.Store.Id,
                [selected], [fixture.Grant], provider.ProviderId, "synthetic-model", "Question?");

            Assert.Equal(SelectedAnswerStatus.TransferNotApproved, result.Status);
            Assert.Null(result.AnswerText);
            Assert.Empty(result.References);
            Assert.Equal(1, approval.Calls);
            Assert.Equal(provider.ProviderId, approval.Context!.ProviderId);
            Assert.Equal("synthetic-model", approval.Context.ModelId);
            Assert.Empty(requests);
        }
    }

    [Theory]
    [InlineData("ollama")]
    [InlineData("lm-studio")]
    [Trait("Suite", "Integration")]
    public async Task CancellationAtLateTransferDecisionNeverInvokesAdapterTransport(string adapter)
    {
        using var fixture = await CreateIndexedWorkspaceAsync();
        var selected = Assert.Single(fixture.Hits, hit => hit.RelativePath == "selected.md");
        var requests = new List<ObservedRequest>();
        var (provider, lifetime) = CreateProvider(adapter, CreateHandler(adapter, requests));
        using (lifetime)
        using (var cancellation = new CancellationTokenSource())
        {
            var approval = new CancelTransfer(cancellation);
            var result = await CreateGenerator(provider, approval).ExecuteAsync(fixture.Store, fixture.Store.Id,
                [selected], [fixture.Grant], provider.ProviderId, "synthetic-model", "Question?", cancellation.Token);

            Assert.Equal(SelectedAnswerStatus.Cancelled, result.Status);
            Assert.Null(result.AnswerText);
            Assert.Empty(result.References);
            Assert.Equal(1, approval.Calls);
            Assert.Empty(requests);
        }
    }

    private static HttpMessageHandler CreateHandler(string adapter, List<ObservedRequest> requests) =>
        new LocalTextModelProviderTests.DelegateHandler(async request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync();
            requests.Add(new ObservedRequest(request.Method.Method, path, request.RequestUri, body));
            if (path == "/api/tags")
                return LocalTextModelProviderTests.Json("""{"models":[{"model":"synthetic-model","name":"Synthetic model"}]}""");
            if (path == "/api/show")
                return LocalTextModelProviderTests.Json("""{"capabilities":["completion"]}""");
            if (path == "/api/v1/models")
                return LocalTextModelProviderTests.Json("""{"models":[{"type":"llm","key":"synthetic-model","display_name":"Synthetic model"}]}""");

            if (!IsInferenceRoute(adapter, path))
                throw new InvalidOperationException("Unexpected synthetic HTTP route.");
            var serializedPrompt = ReadSerializedPrompt(adapter, body);
            using var prompt = JsonDocument.Parse(serializedPrompt);
            var key = Assert.Single(prompt.RootElement.GetProperty("sources").EnumerateArray())
                .GetProperty("key").GetString();
            var response = JsonSerializer.Serialize(new
            {
                answer = "Synthetic adapter answer",
                references = new[] { key }
            });
            return adapter == "ollama"
                ? LocalTextModelProviderTests.StreamResponse($"{{\"message\":{{\"content\":{JsonSerializer.Serialize(response)}}},\"done\":false}}\n{{\"done\":true}}\n")
                : LocalTextModelProviderTests.SseResponse("event: chat.start\ndata: {\"type\":\"chat.start\"}\n\n" +
                      $"event: message.delta\ndata: {{\"type\":\"message.delta\",\"content\":{JsonSerializer.Serialize(response)}}}\n\n" +
                      "event: chat.end\ndata: {\"type\":\"chat.end\",\"result\":{}}\n\n");
        });

    private static (ITextModelProvider Provider, IDisposable Lifetime) CreateProvider(string adapter,
        HttpMessageHandler handler) => adapter switch
    {
        "ollama" => CreateOllama(handler),
        "lm-studio" => CreateLmStudio(handler),
        _ => throw new ArgumentOutOfRangeException(nameof(adapter))
    };

    private static (ITextModelProvider Provider, IDisposable Lifetime) CreateOllama(HttpMessageHandler handler)
    {
        var provider = new OllamaTextModelProvider(Profile, handler);
        return (provider, provider);
    }

    private static (ITextModelProvider Provider, IDisposable Lifetime) CreateLmStudio(HttpMessageHandler handler)
    {
        var provider = new LmStudioTextModelProvider(Profile, handler);
        return (provider, provider);
    }

    private static bool IsMetadataRoute(string adapter, string path) => adapter == "ollama"
        ? path is "/api/tags" or "/api/show"
        : path == "/api/v1/models";

    private static bool IsInferenceRoute(string adapter, string path) => adapter == "ollama"
        ? path == "/api/chat"
        : path == "/api/v1/chat";

    private static string ReadSerializedPrompt(string adapter, string requestBody)
    {
        using var body = JsonDocument.Parse(requestBody);
        return adapter == "ollama"
            ? body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!
            : body.RootElement.GetProperty("input").GetString()!;
    }

    private static void AssertLoopbackTarget(ObservedRequest request)
    {
        Assert.Equal(Uri.UriSchemeHttp, request.Target.Scheme);
        Assert.Equal("127.0.0.1", request.Target.Host);
        Assert.Equal(18473, request.Target.Port);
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
            await File.WriteAllTextAsync(Path.Combine(sourceRoot, "unselected.md"), UnselectedContent);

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
            return new IndexedWorkspace(root, store, grant, hits);
        }
        catch
        {
            root.Dispose();
            throw;
        }
    }

    private static GenerateAnswerFromSelectedContext CreateGenerator(ITextModelProvider provider,
        ISelectedContextTransferApproval approval) => new(
        new BuildSelectedRetrievalContext(new OpenSearchHit(new MarkdownSourceScanner())),
        new StreamTextModelRequest(new TextModelProviderCatalog([provider])), approval);

    private sealed record ObservedRequest(string Method, string Path, Uri Target, string Body);

    private sealed record IndexedWorkspace(TemporaryDirectory Root, WorkspaceStore Store, SourceGrant Grant,
        IReadOnlyList<SearchHit> Hits) : IDisposable
    {
        public void Dispose() => Root.Dispose();
    }

    private sealed class AllowTransfer : ISelectedContextTransferApproval
    {
        public int Calls { get; private set; }
        public SelectedContextTransferApprovalContext? Context { get; private set; }

        public ValueTask<SelectedContextTransferApprovalDecision> DecideAsync(
            SelectedContextTransferApprovalContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            Context = context;
            return ValueTask.FromResult(SelectedContextTransferApprovalDecision.Allow);
        }
    }

    private sealed class DenyTransfer : ISelectedContextTransferApproval
    {
        public int Calls { get; private set; }
        public SelectedContextTransferApprovalContext? Context { get; private set; }

        public ValueTask<SelectedContextTransferApprovalDecision> DecideAsync(
            SelectedContextTransferApprovalContext context, CancellationToken cancellationToken)
        {
            Calls++;
            Context = context;
            return ValueTask.FromResult(SelectedContextTransferApprovalDecision.Deny);
        }
    }

    private sealed class CancelTransfer(CancellationTokenSource cancellation) : ISelectedContextTransferApproval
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
