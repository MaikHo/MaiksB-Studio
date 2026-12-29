using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MaiksB.Studio.Tests;

public sealed class LocalMcpHostTests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ToolFailsClosedForMalformedUtf16PathAndPreservesValidUnicodeControls()
    {
        const string malformed = "docs/\uD800.md";
        const string malformedLow = "docs/\uDC00.md";
        const string replacement = "docs/\uFFFD.md";
        const string validPair = "docs/\U0001F680.md";

        async Task<CallToolResult> Search(params SearchHit[] hits)
        {
            var result = await CreateTool(new FakeIndex([SyntheticSearchIndex.AllowedSourceId], hits,
                respectScope: true), [SyntheticSearchIndex.AllowedSourceId]).SearchDocumentsAsync("synthetic", 10);
            return result;
        }

        var goodHit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            "docs/valid.md", "revision-valid", "synthetic fixture");
        var malformedHits = new[]
        {
            new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
                malformed, "revision-malformed-high", "synthetic fixture"),
            new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
                malformedLow, "revision-malformed-low", "synthetic fixture"),
            new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
                null!, "revision-null-path", "synthetic fixture"),
            new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
                new string('x', 513), "revision-long-path", "synthetic fixture"),
            new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
                "docs/valid.md", null!, "synthetic fixture"),
            new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
                "docs/valid.md", new string('r', 129), "synthetic fixture"),
        };

        foreach (var malformedHit in malformedHits)
        {
            var result = await Search(goodHit, malformedHit);
            Assert.True(result.IsError is true);
            var safeError = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
            Assert.Equal("Search query or adapter response was rejected.", safeError);
            Assert.DoesNotContain("docs/valid.md", safeError, StringComparison.Ordinal);
            Assert.DoesNotContain("revision-valid", safeError, StringComparison.Ordinal);
            Assert.DoesNotContain("revision-malformed", safeError, StringComparison.Ordinal);
            Assert.DoesNotContain("synthetic fixture", safeError, StringComparison.Ordinal);
        }

        var validPairJson = Assert.IsType<TextContentBlock>(Assert.Single((await Search(
            new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
                validPair, "revision-valid-pair", "synthetic fixture"))).Content)).Text;
        var replacementJson = Assert.IsType<TextContentBlock>(Assert.Single((await Search(
            new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
                replacement, "revision-replacement", "synthetic fixture"))).Content)).Text;
        Assert.Equal(validPair, JsonSerializer.Deserialize<PresentedHit[]>(validPairJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))![0].RelativePath);
        Assert.Equal(replacement, JsonSerializer.Deserialize<PresentedHit[]>(replacementJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))![0].RelativePath);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SdkStreamRejectsMalformedUtf16BesideValidHitAndRoundTripsUnicodePath()
    {
        const string malformed = "docs/\uD800.md";
        const string validPair = "docs/\U0001F680.md";
        var goodHit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            "docs/valid.md", "revision-valid", "synthetic fixture");
        var malformedHit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            malformed, "revision-malformed", "synthetic fixture");

        var rejected = await CallThroughSdkStreamAsync([goodHit, malformedHit]);
        Assert.True(rejected.IsError is true);
        var errorText = Assert.IsType<TextContentBlock>(Assert.Single(rejected.Content)).Text;
        Assert.Equal("Search query or adapter response was rejected.", errorText);
        Assert.DoesNotContain("docs/valid.md", errorText, StringComparison.Ordinal);
        Assert.DoesNotContain("revision-valid", errorText, StringComparison.Ordinal);
        Assert.DoesNotContain("revision-malformed", errorText, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic fixture", errorText, StringComparison.Ordinal);

        var unicodeHit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            validPair, "revision-unicode", "synthetic fixture");
        var success = await CallThroughSdkStreamAsync([unicodeHit]);
        Assert.False(success.IsError is true);
        var payload = Assert.IsType<TextContentBlock>(Assert.Single(success.Content)).Text;
        Assert.Equal(validPair, JsonSerializer.Deserialize<PresentedHit[]>(payload,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))![0].RelativePath);
    }

    private static async Task<CallToolResult> CallThroughSdkStreamAsync(IReadOnlyList<SearchHit> hits)
    {
        var fakeIndex = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], hits, respectScope: true);
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();
        await using var services = McpHost.BuildServicesForTesting(clientToServer.Reader.AsStream(),
            serverToClient.Writer.AsStream(), new SearchDocuments(), fakeIndex);
        var server = services.GetRequiredService<McpServer>();
        using var serverCancellation = new CancellationTokenSource();
        var serverTask = server.RunAsync(serverCancellation.Token);
        try
        {
            using var callerDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var client = await McpClient.CreateAsync(new StreamClientTransport(
                    clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
                new McpClientOptions { ProtocolVersion = McpHost.ProtocolVersion },
                cancellationToken: callerDeadline.Token);

            var tools = await client.ListToolsAsync(cancellationToken: callerDeadline.Token);
            var tool = Assert.Single(tools);
            return await client.CallToolAsync(tool.Name,
                new Dictionary<string, object?> { ["query"] = "synthetic", ["limit"] = 10 },
                cancellationToken: callerDeadline.Token);
        }
        finally
        {
            serverCancellation.Cancel();
            await clientToServer.Writer.CompleteAsync();
            await clientToServer.Reader.CompleteAsync();
            await serverToClient.Writer.CompleteAsync();
            await serverToClient.Reader.CompleteAsync();
            try
            {
                await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (OperationCanceledException)
            {
                // The requested server shutdown is expected to cancel its transport read.
            }
        }
    }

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
        Assert.False(tool.JsonSchema.GetProperty("additionalProperties").GetBoolean());

        var result = await client.CallToolAsync(tool.Name,
            new Dictionary<string, object?> { ["query"] = "authorized", ["limit"] = 50 },
            cancellationToken: timeout.Token);
        Assert.False(result.IsError is true, string.Join("\n", result.Content.Select(block => block.ToString())));
        var json = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.True(Encoding.UTF8.GetByteCount(json) <= SearchDocumentsTool.MaximumPayloadUtf8Bytes);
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
    public async Task RawChildWireRejectsUnknownArgumentsAndReturnsToolErrors()
    {
        using var process = StartHostProcess();
        using var discover = await SendRawRequestAsync(process, 1, "server/discover", new Dictionary<string, object?>());
        Assert.True(discover.RootElement.TryGetProperty("result", out _), discover.RootElement.ToString());

        using var list = await SendRawRequestAsync(process, 2, "tools/list", new Dictionary<string, object?>());
        var tool = Assert.Single(list.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray());
        var schema = tool.GetProperty("inputSchema");
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(new[] { "limit", "query" }, schema.GetProperty("properties").EnumerateObject()
            .Select(property => property.Name).Order(StringComparer.Ordinal).ToArray());

        using var valid = await SendRawRequestAsync(process, 3, "tools/call",
            CallArguments(("query", "authorized"), ("limit", 50)));
        Assert.True(valid.RootElement.TryGetProperty("result", out var validResult), valid.RootElement.ToString());
        Assert.False(validResult.GetProperty("isError").GetBoolean());
        var payload = validResult.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.True(Encoding.UTF8.GetByteCount(payload) <= SearchDocumentsTool.MaximumPayloadUtf8Bytes);
        Assert.Contains("revision-a1", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("revision-b1", payload, StringComparison.Ordinal);

        using var invalidLimit = await SendRawRequestAsync(process, 4, "tools/call",
            CallArguments(("query", "authorized"), ("limit", 51)));
        AssertMcpToolError(invalidLimit.RootElement, "limit from 1 through 50");

        using var extraScope = await SendRawRequestAsync(process, 5, "tools/call",
            CallArguments(("query", "authorized"), ("limit", 50),
                ("sourceId", SyntheticSearchIndex.ForeignSourceId)));
        AssertMcpToolError(extraScope.RootElement, "limit from 1 through 50");
        Assert.DoesNotContain(SyntheticSearchIndex.ForeignSourceId, extraScope.RootElement.ToString(), StringComparison.Ordinal);

        using var empty = await SendRawRequestAsync(process, 6, "tools/call",
            CallArguments(("query", "zzznomatch"), ("limit", 10)));
        var emptyResult = empty.RootElement.GetProperty("result");
        Assert.False(emptyResult.GetProperty("isError").GetBoolean());
        Assert.Equal("[]", emptyResult.GetProperty("content")[0].GetProperty("text").GetString());

        process.StandardInput.Close();
        await process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
        Assert.Equal(0, process.ExitCode);
        Assert.Equal(string.Empty, await process.StandardError.ReadToEndAsync());
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("""{"query":"zzznomatch","query":"authorized","limit":10}""")]
    [InlineData("""{"qu\u0065ry":"zzznomatch","query":"authorized","limit":10}""")]
    [InlineData("""{"query":"authorized","limit":51,"limit":1}""")]
    public async Task RawChildWireRejectsAmbiguousArgumentsBeforeSdkDictionaryBinding(string arguments)
    {
        using var process = StartHostProcess();
        using var discover = await SendRawRequestAsync(process, 1, "server/discover", new Dictionary<string, object?>());
        Assert.True(discover.RootElement.TryGetProperty("result", out _));
        // Build raw JSON with the original duplicate names: a Dictionary would collapse them before sending.
        var request = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = RawParams(new Dictionary<string, object?>
            {
                ["name"] = "search_documents",
                ["arguments"] = null,
            }),
        }).Replace("\"arguments\":null", "\"arguments\":" + arguments, StringComparison.Ordinal);
        await process.StandardInput.WriteLineAsync(request);
        await process.StandardInput.FlushAsync();
        process.StandardInput.Close();
        await process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
        Assert.Equal(1, process.ExitCode);
        Assert.Equal(string.Empty, await process.StandardOutput.ReadToEndAsync());
        Assert.Equal("The local MCP research host stopped safely." + Environment.NewLine,
            await process.StandardError.ReadToEndAsync());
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
            var oversizedFrame = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "server/discover",
                ["params"] = RawParams(new Dictionary<string, object?>
                {
                    ["padding"] = new string('a', McpHost.MaximumFrameBytes),
                }),
            });
            Assert.True(Encoding.UTF8.GetByteCount(oversizedFrame) > McpHost.MaximumFrameBytes);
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

        var result = await tool.SearchDocumentsAsync("synthetic", 50);
        Assert.False(result.IsError is true);
        var json = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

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

        Assert.True(result.IsError is true);
        var errorText = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("adapter response was rejected", errorText, StringComparison.Ordinal);
        Assert.DoesNotContain("docs/overview.md", errorText, StringComparison.Ordinal);
        Assert.DoesNotContain("revision-foreign", errorText, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task EmptyScopeAndRevocationDuringSearchNeverReturnHits()
    {
        var hit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            "docs/overview.md", "revision-allowed", "synthetic match");
        var emptyIndex = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [hit], respectScope: true);
        var emptyResult = await CreateTool(emptyIndex, []).SearchDocumentsAsync("synthetic", 10);
        Assert.False(emptyResult.IsError is true);
        Assert.Equal("[]", Assert.IsType<TextContentBlock>(Assert.Single(emptyResult.Content)).Text);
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

        var revokedResult = await pending;
        Assert.False(revokedResult.IsError is true);
        Assert.Equal("[]", Assert.IsType<TextContentBlock>(Assert.Single(revokedResult.Content)).Text);
        Assert.Equal(2, revokingIndex.GrantReads);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task StaleSyntheticWorkspaceSessionIsRejectedBeforeSearchWithoutOutput()
    {
        var hit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            "docs/overview.md", "revision-stale", "stale synthetic body");
        var index = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [hit], respectScope: true,
            isFixtureSessionCurrent: _ => false);

        var result = await CreateTool(index, [SyntheticSearchIndex.AllowedSourceId])
            .SearchDocumentsAsync("synthetic", 10);

        Assert.True(result.IsError is true);
        var error = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.DoesNotContain("revision-stale", error, StringComparison.Ordinal);
        Assert.DoesNotContain("stale synthetic body", error, StringComparison.Ordinal);
        Assert.Equal(1, index.GrantReads);
        Assert.Equal(0, index.SearchCalls);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CurrentSyntheticWorkspaceSessionCanReturnScopedSearchResults()
    {
        var hit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            "docs/overview.md", "revision-current", "current synthetic body");
        var index = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [hit], respectScope: true,
            isFixtureSessionCurrent: _ => true);

        var result = await CreateTool(index, [SyntheticSearchIndex.AllowedSourceId])
            .SearchDocumentsAsync("synthetic", 10);

        Assert.False(result.IsError is true);
        var payload = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("revision-current", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("current synthetic body", payload, StringComparison.Ordinal);
        Assert.Equal(2, index.GrantReads);
        Assert.Equal(1, index.SearchCalls);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task SyntheticWorkspaceSessionStaleAfterSearchReturnsNoOutput()
    {
        var hit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            "docs/overview.md", "revision-stale", "stale synthetic body");
        var searchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishSearch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessionCurrent = true;
        var index = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [hit], respectScope: true,
            isFixtureSessionCurrent: _ => sessionCurrent,
            onSearch: async token =>
            {
                searchStarted.TrySetResult();
                await finishSearch.Task.WaitAsync(token);
                sessionCurrent = false;
            });

        var pending = CreateTool(index, [SyntheticSearchIndex.AllowedSourceId]).SearchDocumentsAsync("synthetic", 10);
        await searchStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        finishSearch.TrySetResult();
        var result = await pending;

        Assert.True(result.IsError is true);
        var error = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.DoesNotContain("revision-stale", error, StringComparison.Ordinal);
        Assert.DoesNotContain("stale synthetic body", error, StringComparison.Ordinal);
        Assert.Equal(2, index.GrantReads);
        Assert.Equal(1, index.SearchCalls);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task InProcessToolEnforcesInputOutputAndCancellationLimits()
    {
        var index = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [], respectScope: true);
        var tool = CreateTool(index, [SyntheticSearchIndex.AllowedSourceId]);
        var invalidQuery = await tool.SearchDocumentsAsync(new string('a', 129), 10);
        Assert.True(invalidQuery.IsError is true);
        var invalidLimit = await tool.SearchDocumentsAsync("synthetic", 51);
        Assert.True(invalidLimit.IsError is true);
        Assert.Equal(0, index.SearchCalls);

        var largeHits = Enumerable.Range(0, 50).Select(number => new SearchHit(
            SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            $"{number:D2}-{new string('a', 500)}.md", new string('b', 128), "synthetic" )).ToArray();
        var largeIndex = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], largeHits, respectScope: true);
        var largeResult = await CreateTool(largeIndex, [SyntheticSearchIndex.AllowedSourceId]).SearchDocumentsAsync("synthetic", 50);
        Assert.True(largeResult.IsError is true);
        Assert.Contains("UTF-8 payload limit", Assert.IsType<TextContentBlock>(Assert.Single(largeResult.Content)).Text,
            StringComparison.Ordinal);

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

        Assert.True(result.IsError is true);
        Assert.Contains("cooperative time limit", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text,
            StringComparison.Ordinal);
        Assert.Equal(1, blockingIndex.SearchCalls);
        Assert.Equal(1, blockingIndex.GrantReads);
        Assert.True(blockingIndex.LastSearchToken.IsCancellationRequested);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ToolDeadlineDoesNotClaimAdapterStoppedAndRejectsLateFixtureHit()
    {
        var hit = new SearchHit(SyntheticSearchIndex.WorkspaceId, SyntheticSearchIndex.AllowedSourceId,
            "docs/late-hit.md", "revision-late", "late synthetic body");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishAdapter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapterFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var index = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [hit], respectScope: true,
            onSearch: async token =>
            {
                using var registration = token.Register(() => cancellationObserved.TrySetResult());
                started.TrySetResult();
                try
                {
                    // Deliberately ignore cancellation until the test releases this synthetic adapter.
                    await finishAdapter.Task;
                }
                finally
                {
                    adapterFinished.TrySetResult();
                }
            });

        var pending = CreateTool(index, [SyntheticSearchIndex.AllowedSourceId])
            .SearchDocumentsAsync("synthetic", 10);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await cancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(index.LastSearchToken.IsCancellationRequested);
            Assert.False(adapterFinished.Task.IsCompleted);
            Assert.False(pending.IsCompleted);
        }
        finally
        {
            // Always release the deliberately non-cooperative fixture if an assertion or watchdog fails.
            finishAdapter.TrySetResult();
        }

        await adapterFinished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(result.IsError is true);
        var error = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("cooperative time limit", error, StringComparison.Ordinal);
        Assert.DoesNotContain("late-hit", error, StringComparison.Ordinal);
        Assert.DoesNotContain("revision-late", error, StringComparison.Ordinal);
        Assert.DoesNotContain("docs/late-hit.md", error, StringComparison.Ordinal);
        Assert.Equal(1, index.SearchCalls);
        Assert.Equal(1, index.GrantReads);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task StreamWireDeadlineReturnsSafeMcpToolError()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fakeIndex = new FakeIndex([SyntheticSearchIndex.AllowedSourceId], [], respectScope: true,
            onSearch: async token =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            });
        var search = new SearchDocuments();
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        await using var services = McpHost.BuildServicesForTesting(clientToServer.Reader.AsStream(),
            serverToClient.Writer.AsStream(), search, fakeIndex);
        var server = services.GetRequiredService<McpServer>();
        using var serverCancellation = new CancellationTokenSource();
        var serverTask = server.RunAsync(serverCancellation.Token);
        var clientTransport = new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream());
        using var callerDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var client = await McpClient.CreateAsync(clientTransport,
            new McpClientOptions { ProtocolVersion = McpHost.ProtocolVersion }, cancellationToken: callerDeadline.Token);

        var tools = await client.ListToolsAsync(cancellationToken: callerDeadline.Token);
        var toolInfo = Assert.Single(tools);
        var startedAt = Stopwatch.GetTimestamp();
        var pending = client.CallToolAsync(toolInfo.Name,
            new Dictionary<string, object?> { ["query"] = "synthetic", ["limit"] = 10 },
            cancellationToken: callerDeadline.Token).AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(10));
        var elapsed = Stopwatch.GetElapsedTime(startedAt);

        Assert.InRange(elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(9));
        Assert.True(result.IsError is true);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("cooperative time limit", text, StringComparison.Ordinal);
        Assert.True(fakeIndex.LastSearchToken.IsCancellationRequested);

        serverCancellation.Cancel();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static SearchDocumentsTool CreateTool(FakeIndex index, IReadOnlyCollection<string> sourceScope)
        => new(new SearchDocuments(), index, SyntheticSearchIndex.WorkspaceId, sourceScope);

    private static Dictionary<string, object?> ToolArguments(params (string Name, object? Value)[] entries)
        => entries.ToDictionary(entry => entry.Name, entry => entry.Value, StringComparer.Ordinal);

    private static Dictionary<string, object?> CallArguments(params (string Name, object? Value)[] entries)
        => new(StringComparer.Ordinal)
        {
            ["name"] = "search_documents",
            ["arguments"] = ToolArguments(entries),
        };

    private static Dictionary<string, object?> RawParams(Dictionary<string, object?> parameters)
    {
        parameters["_meta"] = new Dictionary<string, object?>
        {
            ["io.modelcontextprotocol/protocolVersion"] = McpHost.ProtocolVersion,
            ["io.modelcontextprotocol/clientInfo"] = new Dictionary<string, object?>
            {
                ["name"] = "raw-stdio-test",
                ["version"] = "1.0.0",
            },
            ["io.modelcontextprotocol/clientCapabilities"] = new Dictionary<string, object?>(),
        };
        return parameters;
    }

    private static async Task<JsonDocument> SendRawRequestAsync(Process process, int id, string method,
        Dictionary<string, object?> parameters)
    {
        var request = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
            ["params"] = RawParams(parameters),
        };
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request));
        await process.StandardInput.FlushAsync();
        var response = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(response);
        return JsonDocument.Parse(response!);
    }

    private static void AssertMcpToolError(JsonElement response, string expectedSafeText)
    {
        var result = response.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        var text = result.GetProperty("content")[0].GetProperty("text").GetString();
        Assert.Contains(expectedSafeText, text, StringComparison.Ordinal);
        Assert.DoesNotContain("research-source", text, StringComparison.Ordinal);
    }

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
        Func<CancellationToken, Task>? onSearch = null,
        Func<int, bool>? isFixtureSessionCurrent = null) : ISearchIndex
    {
        public int GrantReads { get; private set; }
        public int SearchCalls { get; private set; }
        public IReadOnlyCollection<string> LastScope { get; private set; } = [];
        public CancellationToken LastSearchToken { get; private set; }

        public Task<IReadOnlyCollection<string>> GetEnabledSourceIdsAsync(string workspaceId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GrantReads++;
            if (isFixtureSessionCurrent?.Invoke(GrantReads) is false)
            {
                throw new SearchWorkspaceMismatchException();
            }

            return Task.FromResult(sourcesForRead?.Invoke(GrantReads) ?? active);
        }

        public async Task<IReadOnlyCollection<SearchGrantVersion>> GetEnabledSearchGrantsAsync(string workspaceId,
            CancellationToken cancellationToken) =>
            (await GetEnabledSourceIdsAsync(workspaceId, cancellationToken)).Select(id => new SearchGrantVersion(id, 0)).ToArray();

        public async Task<IReadOnlyList<SearchHit>> SearchAsync(string workspaceId, string query, int limit,
            IReadOnlyCollection<string> sourceScope, CancellationToken cancellationToken)
        {
            SearchCalls++;
            LastSearchToken = cancellationToken;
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
