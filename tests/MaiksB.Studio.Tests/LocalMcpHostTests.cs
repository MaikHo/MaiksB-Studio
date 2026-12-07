using System.Diagnostics;
using System.Text.Json;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MaiksB.Studio.Tests;

public sealed class LocalMcpHostTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ChildProcessUsesPinnedCurrentProtocolAndExposesOnlyScopedSearch()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var transport = new StdioClientTransport(CreateClientTransportOptions());
        await using var client = await McpClient.CreateAsync(transport,
            new McpClientOptions { ProtocolVersion = McpHost.ProtocolVersion }, cancellationToken: timeout.Token);

        Assert.Equal("2026-07-28", client.NegotiatedProtocolVersion);
        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
        var tool = Assert.Single(tools);
        Assert.Equal("search_documents", tool.Name);
        var parameterNames = tool.JsonSchema.GetProperty("properties").EnumerateObject()
            .Select(property => property.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["limit", "query"], parameterNames);
        Assert.DoesNotContain(parameterNames, name => name is "workspaceId" or "sourceId" or "path");

        var result = await client.CallToolAsync(tool.Name,
            new Dictionary<string, object?> { ["query"] = "authorized", ["limit"] = 50 },
            cancellationToken: timeout.Token);
        Assert.True(result.IsError is not true, string.Join("\n", result.Content.Select(block => block.ToString())));
        var json = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        var hits = JsonSerializer.Deserialize<PresentedHit[]>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var hit = Assert.Single(hits!);
        Assert.Equal("docs/overview.md", hit.RelativePath);
        Assert.Equal("revision-a1", hit.Revision);
        Assert.DoesNotContain("revision-b1", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Synthetic authorized match", json, StringComparison.Ordinal);
        Assert.DoesNotContain("research-source", json, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ChildProcessRejectsOtherProtocolGenerationWithoutDowngrade()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new StdioClientTransport(CreateClientTransportOptions());

        var error = await Record.ExceptionAsync(async () =>
        {
            await using var client = await McpClient.CreateAsync(transport,
                new McpClientOptions { ProtocolVersion = "2025-11-25" }, cancellationToken: timeout.Token);
        });
        var protocolError = Assert.IsType<UnsupportedProtocolVersionException>(error);
        Assert.Equal(McpHost.ProtocolVersion, protocolError.Requested);
        Assert.Contains("not available through the initialize handshake", protocolError.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ChildProcessClosesCleanlyOnEofAndRejectsOversizedFrames()
    {
        using (var process = StartHostProcess())
        {
            process.StandardInput.Close();
            await process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
            Assert.Equal(0, process.ExitCode);
            Assert.Equal(string.Empty, await process.StandardOutput.ReadToEndAsync());
            Assert.Equal(string.Empty, await process.StandardError.ReadToEndAsync());
        }

        using (var process = StartHostProcess())
        {
            var oversizedFrame = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"server/discover\",\"params\":{\"padding\":\"" +
                new string('a', McpHost.MaximumFrameBytes) +
                "\"},\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\",\"io.modelcontextprotocol/clientInfo\":{\"name\":\"test\",\"version\":\"1\"},\"io.modelcontextprotocol/clientCapabilities\":{}}}";
            await process.StandardInput.WriteLineAsync(oversizedFrame);
            process.StandardInput.Close();
            await process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
            Assert.Equal(1, process.ExitCode);
            Assert.Equal(string.Empty, await process.StandardOutput.ReadToEndAsync());
            Assert.Equal("The local MCP research host stopped safely." + Environment.NewLine,
                await process.StandardError.ReadToEndAsync());
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task InProcessToolUsesCoreAndDoesNotReturnForeignSameNamedSourceOrSnippet()
    {
        var allowedHit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            "docs/overview.md", "revision-allowed", "secret-like synthetic body");
        var foreignHit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.ForeignSourceId,
            "docs/overview.md", "revision-foreign", "foreign synthetic body");
        var index = new FakeIndex([SyntheticSearchIndex.AllowedSourceId, SyntheticSearchIndex.ForeignSourceId],
            [allowedHit, foreignHit], respectScope: true);
        var tool = CreateTool(index, [SyntheticSearchIndex.AllowedSourceId]);

        var json = await tool.SearchDocumentsAsync("synthetic", 50);

        var hit = Assert.Single(JsonSerializer.Deserialize<PresentedHit[]>(json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!);
        Assert.Equal("docs/overview.md", hit.RelativePath);
        Assert.Equal("revision-allowed", hit.Revision);
        Assert.DoesNotContain("revision-foreign", json, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic body", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal([SyntheticSearchIndex.AllowedSourceId], index.LastScope);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task InProcessToolFailsClosedWhenAdapterReturnsForeignHit()
    {
        var allowed = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            "docs/overview.md", "revision-allowed", "allowed");
        var foreign = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.ForeignSourceId,
            "docs/overview.md", "revision-foreign", "foreign");
        var index = new FakeIndex([SyntheticSearchIndex.AllowedSourceId, SyntheticSearchIndex.ForeignSourceId],
            [allowed, foreign], respectScope: false);
        var tool = CreateTool(index, [SyntheticSearchIndex.AllowedSourceId]);

        var result = await tool.SearchDocumentsAsync("synthetic", 10);

        Assert.Contains("error", result, StringComparison.Ordinal);
        Assert.DoesNotContain("docs/overview.md", result, StringComparison.Ordinal);
        Assert.DoesNotContain("revision-foreign", result, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task EmptyScopeAndRevocationDuringSearchNeverReturnHits()
    {
        var hit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            "docs/overview.md", "revision-allowed", "synthetic match");
        var emptyIndex = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [hit], respectScope: true);
        var emptyResult = await CreateTool(emptyIndex, []).SearchDocumentsAsync("synthetic", 10);
        Assert.Equal("[]", emptyResult);
        Assert.Equal(0, emptyIndex.SearchCalls);

        var searchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSearch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = true;
        var revokingIndex = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [hit], respectScope: true,
            sourcesForRead: _ => active ? [SyntheticSearchIndex.AllowedSourceId] : [],
            onSearch: async token =>
            {
                searchStarted.TrySetResult();
                await releaseSearch.Task.WaitAsync(token);
            });
        var pending = CreateTool(revokingIndex, [SyntheticSearchIndex.AllowedSourceId]).SearchDocumentsAsync("synthetic", 10);
        await searchStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        active = false;
        releaseSearch.TrySetResult();

        Assert.Equal("[]", await pending);
        Assert.Equal(2, revokingIndex.GrantReads);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task InProcessToolEnforcesInputOutputAndCancellationLimits()
    {
        var index = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [], respectScope: true);
        var tool = CreateTool(index, [SyntheticSearchIndex.AllowedSourceId]);
        Assert.Contains("error", await tool.SearchDocumentsAsync(new string('a', 129), 10), StringComparison.Ordinal);
        Assert.Contains("error", await tool.SearchDocumentsAsync("synthetic", 51), StringComparison.Ordinal);
        Assert.Equal(0, index.SearchCalls);

        var largeHits = Enumerable.Range(0, 50).Select(number => new SearchHit(
            SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            $"{number:D2}-{new string('a', 500)}.md", new string('b', 128), "synthetic" )).ToArray();
        var largeIndex = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], largeHits, respectScope: true);
        var largeResult = await CreateTool(largeIndex, [SyntheticSearchIndex.AllowedSourceId]).SearchDocumentsAsync("synthetic", 50);
        Assert.Contains("output limit", largeResult, StringComparison.Ordinal);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingIndex = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [], respectScope: true,
            onSearch: async token =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            });
        using var cancellation = new CancellationTokenSource();
        var pending = CreateTool(blockingIndex, [SyntheticSearchIndex.AllowedSourceId])
            .SearchDocumentsAsync("synthetic", 10, cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ToolSearchDeadlineCancelsAStalledAdapter()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingIndex = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [], respectScope: true,
            onSearch: async token =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            });
        var pending = CreateTool(blockingIndex, [SyntheticSearchIndex.AllowedSourceId])
            .SearchDocumentsAsync("synthetic", 10);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var result = await pending.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains("timed out", result, StringComparison.Ordinal);
        Assert.Equal(1, blockingIndex.SearchCalls);
        Assert.Equal(1, blockingIndex.GrantReads);
    }

    private static SearchDocumentsTool CreateTool(FakeIndex index, IReadOnlyCollection<string> sourceScope)
        => new(new SearchDocuments(), index, SyntheticSearchIndex.WorkspaceId, sourceScope);

    private static StdioClientTransportOptions CreateClientTransportOptions()
        => new()
        {
            Command = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            Arguments = [typeof(McpHost).Assembly.Location],
            Name = "maiksb-mcp-stdio-integration",
            InheritEnvironmentVariables = false,
            EnvironmentVariables = SafeDotnetEnvironment(),
            ShutdownTimeout = TimeSpan.FromSeconds(5),
        };

    private static Dictionary<string, string?> SafeDotnetEnvironment()
    {
        var allowed = StdioClientTransportOptions.GetDefaultEnvironmentVariables();
        foreach (var name in new[] { "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_X86" })
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (value is not null)
            {
                allowed[name] = value;
            }
        }

        return allowed;
    }

    private static Process StartHostProcess()
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(typeof(McpHost).Assembly.Location);
        foreach (var pair in SafeDotnetEnvironment())
        {
            startInfo.Environment[pair.Key] = pair.Value;
        }

        return Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start MCP fixture process.");
    }

    private sealed record PresentedHit(string RelativePath, string Revision);

    private sealed class FakeIndex(
        IReadOnlyCollection<string> active,
        IReadOnlyList<SearchHit> hits,
        bool respectScope,
        Func<int, IReadOnlyCollection<string>>? sourcesForRead = null,
        Func<CancellationToken, Task>? onSearch = null) : ISearchIndex
    {
        public int GrantReads { get; private set; }
        public int SearchCalls { get; private set; }
        public IReadOnlyCollection<string> LastScope { get; private set; } = [];

        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GrantReads++;
            return Task.FromResult(sourcesForRead?.Invoke(GrantReads) ?? active);
        }

        public async Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken)
        {
            SearchCalls++;
            LastScope = sourceScope.ToArray();
            if (onSearch is not null)
            {
                await onSearch(cancellationToken);
            }

            return hits.Where(hit => !respectScope || sourceScope.Contains(hit.SourceId, StringComparer.Ordinal))
                .Take(limit).ToArray();
        }
    }
}
