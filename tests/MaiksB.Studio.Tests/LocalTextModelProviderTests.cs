using System.Net;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Infrastructure.Models;
using Microsoft.Extensions.DependencyInjection;

namespace MaiksB.Studio.Tests;

[Trait("Suite", "Integration")]
public sealed class LocalTextModelProviderTests
{
    private static readonly LocalModelProviderProfile Profile = new(new Uri("http://127.0.0.1:11434/"), TimeSpan.FromSeconds(2));

    [Theory]
    [InlineData("http://example.invalid/")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("http://127.0.0.1:11434/api/")]
    [InlineData("http://user@127.0.0.1/")]
    [InlineData("http://localhost:11434/")]
    public void ProfileRejectsUnapprovedEndpointShapes(string endpoint)
    {
        Assert.Throws<ArgumentException>(() => new LocalModelProviderProfile(new Uri(endpoint), TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData("http://127.0.0.1:11434/")]
    [InlineData("http://[::1]:1234/")]
    public void ProfileAcceptsNumericLoopbackIpLiterals(string endpoint)
    {
        var profile = new LocalModelProviderProfile(new Uri(endpoint), TimeSpan.FromSeconds(1));
        Assert.Equal(new Uri(endpoint), profile.BaseAddress);
    }

    [Theory]
    [InlineData("http://10.23.4.5:11434/")]
    [InlineData("http://172.31.255.254:1234/")]
    [InlineData("http://192.168.1.8:1234/")]
    [InlineData("https://[fd12:3456:789a::5]:1234/")]
    public void ExplicitLanProfileAcceptsOnlyCanonicalPrivateAddresses(string endpoint)
    {
        var profile = new LocalModelProviderProfile(new Uri(endpoint), TimeSpan.FromSeconds(1),
            allowPrivateLan: true, allowUnencryptedLan: endpoint.StartsWith("http:", StringComparison.Ordinal));
        Assert.True(profile.IsPrivateLan);
    }

    [Theory]
    [InlineData("http://10.23.4.5:11434/", false, false)]
    [InlineData("http://10.23.4.5:11434/", true, false)]
    [InlineData("http://8.8.8.8:11434/", true, true)]
    [InlineData("http://169.254.1.2:11434/", true, true)]
    [InlineData("http://localhost:11434/", true, true)]
    [InlineData("http://[fe80::1%251]:11434/", true, true)]
    [InlineData("http://[::ffff:10.23.4.5]:11434/", true, true)]
    [InlineData("http://[FD12:3456:789A::5]:1234/", true, true)]
    [InlineData("http://10.023.4.5:11434/", true, true)]
    [InlineData("http://10.23.4.5:0/", true, true)]
    [InlineData("http://user@10.23.4.5:11434/", true, true)]
    [InlineData("http://10.23.4.5:11434/api/", true, true)]
    [InlineData("http://10.23.4.5:11434/../", true, true)]
    public void ProfileRejectsUnapprovedOrAmbiguousLanEndpoint(string endpoint, bool allowLan, bool acknowledgeHttp)
    {
        Assert.Throws<ArgumentException>(() => new LocalModelProviderProfile(new Uri(endpoint), TimeSpan.FromSeconds(1),
            allowPrivateLan: allowLan, allowUnencryptedLan: acknowledgeHttp));
    }

    [Fact]
    public void ExplicitLanConnectionBindingRequiresTheExactNumericAddressAndPort()
    {
        var profile = new LocalModelProviderProfile(new Uri("http://10.23.4.5:11434/"), TimeSpan.FromSeconds(1),
            allowPrivateLan: true, allowUnencryptedLan: true);
        Assert.True(LocalModelProviderHttpTransport.IsPermittedConnectTarget(profile, new DnsEndPoint("10.23.4.5", 11434)));
        Assert.False(LocalModelProviderHttpTransport.IsPermittedConnectTarget(profile, new DnsEndPoint("10.23.4.6", 11434)));
        Assert.False(LocalModelProviderHttpTransport.IsPermittedConnectTarget(profile, new DnsEndPoint("10.23.4.5", 11435)));
        Assert.False(LocalModelProviderHttpTransport.IsPermittedConnectTarget(profile, new DnsEndPoint("provider.invalid", 11434)));
    }

    [Theory]
    [InlineData("ollama")]
    [InlineData("lm-studio")]
    public async Task BothProvidersUseOnlyTheirExplicitSyntheticLanAuthority(string providerId)
    {
        var endpoint = providerId == "ollama" ? "http://10.23.4.5:11434/" : "https://[fd12:3456:789a::5]:1234/";
        var profile = new LocalModelProviderProfile(new Uri(endpoint), TimeSpan.FromSeconds(1),
            allowPrivateLan: true, allowUnencryptedLan: providerId == "ollama");
        Uri? observed = null;
        using var providerLifetime = (IDisposable)(providerId == "ollama"
            ? new OllamaTextModelProvider(profile, new DelegateHandler(request =>
            {
                observed = request.RequestUri;
                return Task.FromResult(Json("{\"models\":[]}"));
            }))
            : new LmStudioTextModelProvider(profile, new DelegateHandler(request =>
            {
                observed = request.RequestUri;
                return Task.FromResult(Json("{\"models\":[]}"));
            })));
        var provider = (ITextModelProvider)providerLifetime;

        var status = await provider.CheckConnectionAsync(CancellationToken.None);

        Assert.True(status.IsAvailable);
        Assert.Equal(profile.BaseAddress.GetLeftPart(UriPartial.Authority), observed!.GetLeftPart(UriPartial.Authority));
        Assert.Equal(providerId == "ollama" ? "/api/tags" : "/api/v1/models", observed.AbsolutePath);
    }

    [Fact]
    public void TransportDisablesProxyAndRedirects()
    {
        using var handler = LocalModelProviderHttpTransport.CreateHandler(TimeSpan.FromSeconds(1));
        Assert.False(handler.UseProxy);
        Assert.False(handler.AllowAutoRedirect);
    }

    [Fact]
    public void ExplicitLanHandlerBindsConnectionsAndStillDisablesProxyAndRedirects()
    {
        var profile = new LocalModelProviderProfile(new Uri("https://[fd12:3456:789a::5]:1234/"), TimeSpan.FromSeconds(1),
            allowPrivateLan: true);
        using var handler = LocalModelProviderHttpTransport.CreateHandler(profile);
        Assert.NotNull(handler.ConnectCallback);
        Assert.False(handler.UseProxy);
        Assert.False(handler.AllowAutoRedirect);
    }

    [Fact]
    public void CatalogCreatesIndependentLanAdaptersWithoutMutatingItsRegisteredLoopbackAdapters()
    {
        using var ollama = new OllamaTextModelProvider(Profile);
        using var lmStudio = new LmStudioTextModelProvider(new LocalModelProviderProfile(
            new Uri("http://127.0.0.1:1234/"), TimeSpan.FromSeconds(2)));
        var catalog = new TextModelProviderCatalog([ollama, lmStudio]);

        var lanOllama = catalog.CreatePrivateLanProvider("ollama", new Uri("https://10.23.4.5:11434/"), false);
        var lanLmStudio = catalog.CreatePrivateLanProvider("lm-studio", new Uri("http://[fd12:3456:789a::5]:1234/"), true);
        using var ollamaLifetime = (IDisposable)lanOllama;
        using var lmStudioLifetime = (IDisposable)lanLmStudio;
        var profiledCatalog = catalog.WithProvider(lanOllama);

        Assert.IsType<OllamaTextModelProvider>(lanOllama);
        Assert.IsType<LmStudioTextModelProvider>(lanLmStudio);
        Assert.True(profiledCatalog.TryGetProvider("ollama", out var selected));
        Assert.Same(lanOllama, selected);
        Assert.True(catalog.TryGetProvider("ollama", out var defaultProvider));
        Assert.Same(ollama, defaultProvider);
        Assert.True(catalog.TryGetProvider("lm-studio", out var defaultLmStudio));
        Assert.Same(lmStudio, defaultLmStudio);
    }

    [Theory]
    [InlineData("api/not-approved")]
    [InlineData("../api/tags")]
    [InlineData("api/tags?query=synthetic")]
    [InlineData("api/tags#fragment")]
    [InlineData("http://10.23.4.6:11434/api/tags")]
    [InlineData("http://10.23.4.5:11435/api/tags")]
    public async Task LanTransportRejectsUnexpectedPathQueryFragmentOrAuthorityBeforeHandler(string requestTarget)
    {
        var profile = new LocalModelProviderProfile(new Uri("http://10.23.4.5:11434/"), TimeSpan.FromSeconds(1),
            allowPrivateLan: true, allowUnencryptedLan: true);
        var handlerCalls = 0;
        using var transport = new LocalModelProviderHttpTransport(profile, new DelegateHandler(_ =>
        {
            handlerCalls++;
            return Task.FromResult(Json("{}"));
        }));
        using var operation = transport.BeginOperation(CancellationToken.None);
        using var request = new HttpRequestMessage(HttpMethod.Get, requestTarget);

        var failure = await Assert.ThrowsAsync<TextModelProviderException>(() => transport.SendAsync(request, operation));

        Assert.Equal(TextModelProviderErrorKind.RequestRejected, failure.Kind);
        Assert.Equal(0, handlerCalls);
    }

    [Fact]
    public async Task OllamaConnectionAndModelListArePromptFreeAndExcludeEmbeddingModels()
    {
        var requests = new List<(string Method, string Path, string Body)>();
        using var provider = new OllamaTextModelProvider(Profile, new DelegateHandler(async request =>
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
            requests.Add((request.Method.Method, request.RequestUri!.AbsolutePath, body));
            return request.RequestUri.AbsolutePath switch
            {
                "/api/tags" => Json("""{"models":[{"model":"chat:latest","name":"chat:latest"},{"model":"embed:latest","name":"embed:latest"}]}"""),
                "/api/show" when body.Contains("chat:latest", StringComparison.Ordinal) => Json("""{"capabilities":["completion"]}"""),
                "/api/show" => Json("""{"capabilities":["embedding"]}"""),
                _ => throw new InvalidOperationException("Unexpected synthetic request.")
            };
        }));

        var status = await provider.CheckConnectionAsync(CancellationToken.None);
        var models = await provider.ListModelsAsync(CancellationToken.None);

        Assert.True(status.IsAvailable);
        Assert.Equal(2, status.ModelCount);
        Assert.Equal(new[] { "chat:latest" }, models.Select(model => model.Id));
        Assert.Equal(4, requests.Count);
        Assert.All(requests.Where(request => request.Path == "/api/tags"), request => Assert.Equal("GET", request.Method));
        Assert.All(requests.Where(request => request.Path == "/api/show"), request =>
        {
            Assert.Equal("POST", request.Method);
            Assert.DoesNotContain("prompt", request.Body, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task OllamaOmitsModelsWithRemoteMetadataFromTagsOrModelInfo()
    {
        var chatRequests = 0;
        using var provider = new OllamaTextModelProvider(Profile, new DelegateHandler(async request =>
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
            return request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => Json("""{"models":[{"model":"local","name":"Local"},{"model":"remote-tag","name":"Remote tag","remote_model":null},{"model":"remote-show","name":"Remote show"}]}"""),
                "/api/show" when body.Contains("remote-show", StringComparison.Ordinal) => Json("""{"capabilities":["completion"],"remote_host":"ollama.com"}"""),
                "/api/show" => Json("""{"capabilities":["completion"]}"""),
                "/api/chat" => CountChat(),
                _ => throw new InvalidOperationException("Unexpected synthetic request.")
            };
        }));

        var models = await provider.ListModelsAsync(CancellationToken.None);
        Assert.Equal(new[] { "local" }, models.Select(model => model.Id));
        Assert.Equal(0, chatRequests);

        HttpResponseMessage CountChat()
        {
            chatRequests++;
            return StreamResponse("{\"message\":{\"content\":\"unexpected\"},\"done\":true}\n");
        }
    }

    [Theory]
    [InlineData("tags")]
    [InlineData("show")]
    [InlineData("unknown")]
    public async Task OllamaRejectsUnapprovedModelBeforeSendingPrompt(string scenario)
    {
        var chatRequests = 0;
        using var provider = new OllamaTextModelProvider(Profile, new DelegateHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? "" : request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (path == "/api/tags")
                return Task.FromResult(Json(scenario == "tags"
                    ? """{"models":[{"model":"candidate","name":"Candidate","remote_model":"cloud-model"}]}"""
                    : """{"models":[{"model":"candidate","name":"Candidate"}]}"""));
            if (path == "/api/show")
                return Task.FromResult(Json(scenario == "show"
                    ? """{"capabilities":["completion"],"remote_host":"cloud.example"}"""
                    : """{"capabilities":["completion"]}"""));
            if (path == "/api/chat")
            {
                chatRequests++;
                Assert.Contains("synthetic prompt", body, StringComparison.Ordinal);
                return Task.FromResult(StreamResponse("{\"message\":{\"content\":\"unexpected\"},\"done\":true}\n"));
            }
            throw new InvalidOperationException("Unexpected synthetic request.");
        }));

        var failure = await Assert.ThrowsAsync<TextModelProviderException>(async () =>
            await Collect(provider.StreamAsync(scenario == "unknown" ? "not-listed" : "candidate", "synthetic prompt", CancellationToken.None)));
        Assert.Equal(scenario == "unknown" ? TextModelProviderErrorKind.ModelUnavailable : TextModelProviderErrorKind.ModelNotLocal, failure.Kind);
        Assert.Equal(0, chatRequests);
    }

    [Theory]
    [InlineData("ollama")]
    [InlineData("lm-studio")]
    public async Task NonObjectModelListJsonRootsAreTypedInvalidResponses(string adapter)
    {
        if (adapter == "ollama")
        {
            using var provider = new OllamaTextModelProvider(Profile, new DelegateHandler(_ => Task.FromResult(Json("[]"))));
            var failure = await Assert.ThrowsAsync<TextModelProviderException>(() => provider.ListModelsAsync(CancellationToken.None));
            Assert.Equal(TextModelProviderErrorKind.InvalidResponse, failure.Kind);
        }
        else
        {
            using var provider = new LmStudioTextModelProvider(Profile, new DelegateHandler(_ => Task.FromResult(Json("[]"))));
            var failure = await Assert.ThrowsAsync<TextModelProviderException>(() => provider.ListModelsAsync(CancellationToken.None));
            Assert.Equal(TextModelProviderErrorKind.InvalidResponse, failure.Kind);
        }
    }

    [Fact]
    public async Task OllamaNonObjectModelInfoRootIsTypedInvalidResponse()
    {
        using var provider = new OllamaTextModelProvider(Profile, new DelegateHandler(request =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/api/tags"
                ? Json("""{"models":[{"model":"candidate","name":"Candidate"}]}""")
                : Json("[]"))));
        var failure = await Assert.ThrowsAsync<TextModelProviderException>(() => provider.ListModelsAsync(CancellationToken.None));
        Assert.Equal(TextModelProviderErrorKind.InvalidResponse, failure.Kind);
    }

    [Fact]
    public async Task TransportRejectsUnverifiedRequestTargetsBeforeHandler()
    {
        var calls = 0;
        using var transport = new LocalModelProviderHttpTransport(Profile, new DelegateHandler(_ =>
        {
            calls++;
            return Task.FromResult(Json("{}"));
        }));
        using var operation = transport.BeginOperation(CancellationToken.None);
        foreach (var target in new[] { "https://example.invalid/api/tags", "//example.invalid/api/tags", "api/other" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, target);
            var error = await Assert.ThrowsAsync<TextModelProviderException>(() => transport.SendAsync(request, operation));
            Assert.Equal(TextModelProviderErrorKind.RequestRejected, error.Kind);
        }
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task OversizedPromptIsRejectedBeforeAnyProviderRequest()
    {
        var calls = 0;
        using var provider = new OllamaTextModelProvider(Profile, new DelegateHandler(_ =>
        {
            calls++;
            return Task.FromResult(Json("{}"));
        }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Collect(provider.StreamAsync("model", new string('x', 1024 * 1024 + 1), CancellationToken.None)));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task LmStudioListsOnlyLlmModelsWithoutSendingPrompt()
    {
        string? method = null;
        string? path = null;
        using var provider = new LmStudioTextModelProvider(Profile, new DelegateHandler(request =>
        {
            method = request.Method.Method;
            path = request.RequestUri!.AbsolutePath;
            Assert.Null(request.Content);
            return Task.FromResult(Json("""{"models":[{"type":"llm","key":"local-chat","display_name":"Local chat"},{"type":"embedding","key":"embed","display_name":"Embed"},{"type":"decision","key":"decision","display_name":"Decision"}]}"""));
        }));

        var status = await provider.CheckConnectionAsync(CancellationToken.None);
        var models = await provider.ListModelsAsync(CancellationToken.None);

        Assert.True(status.IsAvailable);
        Assert.Equal(3, status.ModelCount);
        Assert.Equal(new[] { "local-chat" }, models.Select(model => model.Id));
        Assert.Equal("GET", method);
        Assert.Equal("/api/v1/models", path);
    }

    [Fact]
    public async Task OllamaRequiresDoneAndEmitsOnlyTextThenCompletion()
    {
        string? requestBody = null;
        using var provider = new OllamaTextModelProvider(Profile, new DelegateHandler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/tags")
                return Json("""{"models":[{"model":"chat","name":"Chat"}]}""");
            if (request.RequestUri.AbsolutePath == "/api/show")
                return Json("""{"capabilities":["completion"]}""");
            requestBody = await request.Content!.ReadAsStringAsync();
            return StreamResponse("{\"message\":{\"role\":\"assistant\",\"content\":\"hi\"},\"done\":false}\n" +
                "{\"message\":{\"content\":\"!\"},\"done\":true,\"done_reason\":\"stop\"}\n");
        }));

        var events = await Collect(provider.StreamAsync("chat", "synthetic prompt", CancellationToken.None));

        Assert.Equal(new TextModelStreamEvent[] { new TextModelTextDelta("hi"), new TextModelTextDelta("!"), new TextModelStreamCompleted() }, events);
        using var body = JsonDocument.Parse(requestBody!);
        Assert.Equal("synthetic prompt", body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
    }

    [Fact]
    public async Task OllamaLengthFinishIsResponseLimitFailureInProviderAndCoreRequest()
    {
        using var provider = new OllamaTextModelProvider(Profile, new DelegateHandler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => Json("""{"models":[{"model":"chat","name":"Chat"}]}"""),
                "/api/show" => Json("""{"capabilities":["completion"]}"""),
                _ => StreamResponse("{\"message\":{\"content\":\"partial\"},\"done\":false}\n" +
                    "{\"message\":{\"content\":\"tail\"},\"done\":true,\"done_reason\":\"length\"}\n")
            })));

        var providerEvents = new List<TextModelStreamEvent>();
        var providerFailure = await Assert.ThrowsAsync<TextModelProviderException>(async () =>
        {
            await foreach (var item in provider.StreamAsync("chat", "prompt", CancellationToken.None)) providerEvents.Add(item);
        });
        Assert.Equal(TextModelProviderErrorKind.ResponseLimitExceeded, providerFailure.Kind);
        Assert.Equal(new TextModelStreamEvent[] { new TextModelTextDelta("partial"), new TextModelTextDelta("tail") }, providerEvents);
        Assert.DoesNotContain(providerEvents, item => item is TextModelStreamCompleted);

        var requestEvents = new List<TextModelRequestEvent>();
        await foreach (var item in new StreamTextModelRequest(new TextModelProviderCatalog([provider]))
                           .ExecuteAsync("ollama", "chat", "prompt")) requestEvents.Add(item);
        Assert.Equal(new TextModelRequestEvent[]
        {
            new TextModelRequestStreamEvent(new TextModelTextDelta("partial")),
            new TextModelRequestStreamEvent(new TextModelTextDelta("tail")),
            new TextModelRequestFailed(TextModelProviderErrorKind.ResponseLimitExceeded)
        }, requestEvents);
        Assert.DoesNotContain(requestEvents, item => item is TextModelRequestStreamEvent { StreamEvent: TextModelStreamCompleted });
        Assert.DoesNotContain("done_reason", string.Join("", requestEvents), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData(null)]
    [InlineData("other")]
    public async Task OllamaStopMissingAndOtherDoneReasonsCompleteInProviderAndCoreRequest(string? doneReason)
    {
        using var provider = new OllamaTextModelProvider(Profile, new DelegateHandler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => Json("""{"models":[{"model":"chat","name":"Chat"}]}"""),
                "/api/show" => Json("""{"capabilities":["completion"]}"""),
                _ => StreamResponse("{\"message\":{\"content\":\"first\"},\"done\":false}\n" +
                    (doneReason is null
                        ? "{\"message\":{\"content\":\"last\"},\"done\":true}\n"
                        : $"{{\"message\":{{\"content\":\"last\"}},\"done\":true,\"done_reason\":{JsonSerializer.Serialize(doneReason)}}}\n"))
            })));

        var providerEvents = await Collect(provider.StreamAsync("chat", "prompt", CancellationToken.None));
        Assert.Equal(new TextModelStreamEvent[]
        {
            new TextModelTextDelta("first"),
            new TextModelTextDelta("last"),
            new TextModelStreamCompleted()
        }, providerEvents);

        var requestEvents = new List<TextModelRequestEvent>();
        await foreach (var item in new StreamTextModelRequest(new TextModelProviderCatalog([provider]))
                           .ExecuteAsync("ollama", "chat", "prompt")) requestEvents.Add(item);
        Assert.Equal(new TextModelRequestEvent[]
        {
            new TextModelRequestStreamEvent(new TextModelTextDelta("first")),
            new TextModelRequestStreamEvent(new TextModelTextDelta("last")),
            new TextModelRequestStreamEvent(new TextModelStreamCompleted())
        }, requestEvents);
    }

    [Fact]
    public async Task OllamaLengthFinishDoesNotOverrideCancellationAfterFinalDelta()
    {
        using var cancellation = new CancellationTokenSource();
        var timeout = TimeSpan.FromSeconds(30);
        var clock = new ManualTimestampProvider();
        using var provider = CreateOllamaLengthFinishProvider(timeout, clock);
        var seen = new List<TextModelStreamEvent>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var item in provider.StreamAsync("chat", "prompt", cancellation.Token))
            {
                seen.Add(item);
                if (item is TextModelTextDelta { Text: "tail" }) { clock.Advance(timeout); cancellation.Cancel(); }
            }
        });

        Assert.Equal(new TextModelStreamEvent[] { new TextModelTextDelta("partial"), new TextModelTextDelta("tail") }, seen);
        using var coreCancellation = new CancellationTokenSource();
        var coreClock = new ManualTimestampProvider();
        using var coreProvider = CreateOllamaLengthFinishProvider(timeout, coreClock);
        var requestEvents = new List<TextModelRequestEvent>();
        await foreach (var item in new StreamTextModelRequest(new TextModelProviderCatalog([coreProvider]))
                           .ExecuteAsync("ollama", "chat", "prompt", coreCancellation.Token))
        {
            requestEvents.Add(item);
            if (item is TextModelRequestStreamEvent { StreamEvent: TextModelTextDelta { Text: "tail" } })
                { coreClock.Advance(timeout); coreCancellation.Cancel(); }
        }
        Assert.Equal(new TextModelRequestEvent[]
        {
            new TextModelRequestStreamEvent(new TextModelTextDelta("partial")),
            new TextModelRequestStreamEvent(new TextModelTextDelta("tail")),
            new TextModelRequestCancelled()
        }, requestEvents);
    }

    [Theory]
    [InlineData("length")]
    [InlineData("stop")]
    public async Task OllamaTerminalFrameDoesNotOverrideElapsedDeadlineAfterFinalDelta(string reason)
    {
        var timeout = TimeSpan.FromSeconds(30);
        var clock = new ManualTimestampProvider();
        using var provider = CreateOllamaLengthFinishProvider(timeout, clock, reason);
        var providerEvents = new List<TextModelStreamEvent>();
        var providerFailure = await Assert.ThrowsAsync<TextModelProviderException>(async () =>
        {
            await foreach (var item in provider.StreamAsync("chat", "prompt", CancellationToken.None))
            {
                providerEvents.Add(item);
                if (item is TextModelTextDelta { Text: "tail" }) clock.Advance(timeout);
            }
        });
        Assert.Equal(TextModelProviderErrorKind.TimedOut, providerFailure.Kind);
        Assert.Equal(new TextModelStreamEvent[] { new TextModelTextDelta("partial"), new TextModelTextDelta("tail") }, providerEvents);

        var coreClock = new ManualTimestampProvider();
        using var coreProvider = CreateOllamaLengthFinishProvider(timeout, coreClock, reason);
        var requestEvents = new List<TextModelRequestEvent>();
        await foreach (var item in new StreamTextModelRequest(new TextModelProviderCatalog([coreProvider]))
                           .ExecuteAsync("ollama", "chat", "prompt"))
        {
            requestEvents.Add(item);
            if (item is TextModelRequestStreamEvent { StreamEvent: TextModelTextDelta { Text: "tail" } })
                coreClock.Advance(timeout);
        }
        Assert.Equal(new TextModelRequestEvent[]
        {
            new TextModelRequestStreamEvent(new TextModelTextDelta("partial")),
            new TextModelRequestStreamEvent(new TextModelTextDelta("tail")),
            new TextModelRequestFailed(TextModelProviderErrorKind.TimedOut)
        }, requestEvents);
    }

    private sealed class ManualTimestampProvider : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        public void Advance(TimeSpan elapsed) => _timestamp += elapsed.Ticks;
    }

    [Fact]
    public async Task OllamaUnpairedSurrogateDoneReasonIsTypedInvalidResponse()
    {
        using var provider = new OllamaTextModelProvider(Profile, new DelegateHandler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => Json("""{"models":[{"model":"chat","name":"Chat"}]}"""),
                "/api/show" => Json("""{"capabilities":["completion"]}"""),
                _ => StreamResponse("{\"message\":{\"content\":\"partial\"},\"done\":false}\n" +
                    "{\"message\":{\"content\":\"tail\"},\"done\":true,\"done_reason\":\"\\ud800\"}\n")
            })));

        var seen = new List<TextModelStreamEvent>();
        var failure = await Assert.ThrowsAsync<TextModelProviderException>(async () =>
        {
            await foreach (var item in provider.StreamAsync("chat", "prompt", CancellationToken.None)) seen.Add(item);
        });
        Assert.Equal(TextModelProviderErrorKind.InvalidResponse, failure.Kind);
        Assert.Equal(new TextModelStreamEvent[] { new TextModelTextDelta("partial"), new TextModelTextDelta("tail") }, seen);

        using var coreProvider = new OllamaTextModelProvider(Profile, new DelegateHandler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => Json("""{"models":[{"model":"chat","name":"Chat"}]}"""),
                "/api/show" => Json("""{"capabilities":["completion"]}"""),
                _ => StreamResponse("{\"message\":{\"content\":\"partial\"},\"done\":false}\n" +
                    "{\"message\":{\"content\":\"tail\"},\"done\":true,\"done_reason\":\"\\ud800\"}\n")
            })));
        var requestEvents = new List<TextModelRequestEvent>();
        await foreach (var item in new StreamTextModelRequest(new TextModelProviderCatalog([coreProvider]))
                           .ExecuteAsync("ollama", "chat", "prompt")) requestEvents.Add(item);
        Assert.Equal(new TextModelRequestEvent[]
        {
            new TextModelRequestStreamEvent(new TextModelTextDelta("partial")),
            new TextModelRequestStreamEvent(new TextModelTextDelta("tail")),
            new TextModelRequestFailed(TextModelProviderErrorKind.InvalidResponse)
        }, requestEvents);
    }

    [Fact]
    public async Task OllamaMidStreamErrorAndMissingDoneAreTypedFailuresWithoutCompletion()
    {
        using var errorProvider = new OllamaTextModelProvider(Profile, new DelegateHandler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => Json("""{"models":[{"model":"chat","name":"Chat"}]}"""),
                "/api/show" => Json("""{"capabilities":["completion"]}"""),
                _ => StreamResponse("{\"message\":{\"content\":\"partial\"},\"done\":false}\n" +
                    "{\"error\":\"synthetic private detail\"}\n")
            })));
        var seen = new List<TextModelStreamEvent>();
        var failure = await Assert.ThrowsAsync<TextModelProviderException>(async () =>
        {
            await foreach (var item in errorProvider.StreamAsync("chat", "prompt", CancellationToken.None)) seen.Add(item);
        });
        Assert.Equal(TextModelProviderErrorKind.RequestRejected, failure.Kind);
        Assert.DoesNotContain("synthetic private detail", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(seen, item => item is TextModelStreamCompleted);

        using var incompleteProvider = new OllamaTextModelProvider(Profile, new DelegateHandler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => Json("""{"models":[{"model":"chat","name":"Chat"}]}"""),
                "/api/show" => Json("""{"capabilities":["completion"]}"""),
                _ => StreamResponse("{\"message\":{\"content\":\"partial\"},\"done\":false}\n")
            })));
        var incomplete = await Assert.ThrowsAsync<TextModelProviderException>(async () =>
        {
            await foreach (var _ in incompleteProvider.StreamAsync("chat", "prompt", CancellationToken.None)) { }
        });
        Assert.Equal(TextModelProviderErrorKind.InvalidResponse, incomplete.Kind);
    }

    [Fact]
    public async Task LmStudioRequiresNamedSseCompletionAndDoesNotAppendAggregateOutput()
    {
        string? requestBody = null;
        using var provider = new LmStudioTextModelProvider(Profile, new DelegateHandler(async request =>
        {
            Assert.Equal("POST", request.Method.Method);
            Assert.Equal("/api/v1/chat", request.RequestUri!.AbsolutePath);
            requestBody = await request.Content!.ReadAsStringAsync();
            return SseResponse(
            "event: chat.start\ndata: {\"type\":\"chat.start\"}\n\n" +
            "event: reasoning.delta\ndata: {\"type\":\"reasoning.delta\",\"content\":\"hidden\"}\n\n" +
            "event: message.delta\ndata: {\"type\":\"message.delta\",\"content\":\"answer\"}\n\n" +
            "event: chat.end\ndata: {\"type\":\"chat.end\",\"result\":{\"output\":\"answer\"}}\n\n");
        }));

        var events = await Collect(provider.StreamAsync("local-chat", "synthetic", CancellationToken.None));
        Assert.Equal(new TextModelStreamEvent[] { new TextModelTextDelta("answer"), new TextModelStreamCompleted() }, events);
        using (var body = JsonDocument.Parse(requestBody!))
        {
            Assert.Equal(new[] { "input", "model", "store", "stream" }, body.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
            Assert.Equal("synthetic", body.RootElement.GetProperty("input").GetString());
            Assert.Equal("local-chat", body.RootElement.GetProperty("model").GetString());
            Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
            Assert.False(body.RootElement.GetProperty("store").GetBoolean());
        }

        using var unfinishedProvider = new LmStudioTextModelProvider(Profile, new DelegateHandler(_ => Task.FromResult(SseResponse(
            "event: chat.start\ndata: {\"type\":\"chat.start\"}\n\n" +
            "event: chat.end\ndata: {\"type\":\"chat.end\",\"result\":{}}\n"))));
        var failure = await Assert.ThrowsAsync<TextModelProviderException>(async () =>
        {
            await foreach (var _ in unfinishedProvider.StreamAsync("local-chat", "synthetic", CancellationToken.None)) { }
        });
        Assert.Equal(TextModelProviderErrorKind.InvalidResponse, failure.Kind);
    }

    [Fact]
    public async Task LmStudioErrorEventIsTypedAndNeverCompletes()
    {
        using var provider = new LmStudioTextModelProvider(Profile, new DelegateHandler(_ => Task.FromResult(SseResponse(
            "event: chat.start\ndata: {\"type\":\"chat.start\"}\n\n" +
            "event: error\ndata: {\"type\":\"error\",\"message\":\"synthetic private detail\"}\n\n"))));
        var seen = new List<TextModelStreamEvent>();
        var failure = await Assert.ThrowsAsync<TextModelProviderException>(async () =>
        {
            await foreach (var item in provider.StreamAsync("local-chat", "synthetic", CancellationToken.None)) seen.Add(item);
        });
        Assert.Equal(TextModelProviderErrorKind.RequestRejected, failure.Kind);
        Assert.DoesNotContain(seen, item => item is TextModelStreamCompleted);
    }

    [Fact]
    public async Task CancellationAndTimeoutAreDistinctAndRedirectIsNotFollowed()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var blockedProvider = new OllamaTextModelProvider(Profile, new DelegateHandler(async (_, token) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("unreachable");
        }));
        using var cancellation = new CancellationTokenSource();
        var cancelledTask = Collect(blockedProvider.StreamAsync("chat", "synthetic", cancellation.Token));
        await entered.Task;
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledTask);

        using var timeoutProvider = new OllamaTextModelProvider(
            new LocalModelProviderProfile(new Uri("http://127.0.0.1:11434/"), TimeSpan.FromMilliseconds(50)),
            new DelegateHandler(async (_, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException("unreachable");
            }));
        var timeout = await Assert.ThrowsAsync<TextModelProviderException>(() => timeoutProvider.CheckConnectionAsync(CancellationToken.None));
        Assert.Equal(TextModelProviderErrorKind.TimedOut, timeout.Kind);

        var calls = 0;
        using var redirectProvider = new OllamaTextModelProvider(Profile, new DelegateHandler(request =>
        {
            calls++;
            Assert.Equal("127.0.0.1", request.RequestUri!.Host);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://example.invalid/") } });
        }));
        var redirect = await Assert.ThrowsAsync<TextModelProviderException>(() => redirectProvider.CheckConnectionAsync(CancellationToken.None));
        Assert.Equal(TextModelProviderErrorKind.RequestRejected, redirect.Kind);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void CatalogAcceptsThirdSyntheticAdapterWithoutCoreChanges()
    {
        var first = new StubProvider("ollama");
        var second = new StubProvider("lm-studio");
        var third = new StubProvider("synthetic-third");
        var services = new ServiceCollection();
        services.AddSingleton<ITextModelProvider>(first);
        services.AddSingleton<ITextModelProvider>(second);
        services.AddSingleton<ITextModelProvider>(third);
        services.AddSingleton(provider => new TextModelProviderCatalog(provider.GetServices<ITextModelProvider>()));
        using var serviceProvider = services.BuildServiceProvider();
        var catalog = serviceProvider.GetRequiredService<TextModelProviderCatalog>();

        Assert.True(catalog.TryGetProvider("synthetic-third", out var resolved));
        Assert.Same(third, resolved);
        Assert.Equal(new[] { "lm-studio", "ollama", "synthetic-third" }, catalog.Providers.Select(provider => provider.ProviderId));

        services.AddSingleton<ITextModelProvider>(new StubProvider("ollama"));
        using var duplicateProvider = services.BuildServiceProvider();
        Assert.Throws<ArgumentException>(() => duplicateProvider.GetRequiredService<TextModelProviderCatalog>());
    }

    internal static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    internal static HttpResponseMessage StreamResponse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/x-ndjson")
    };

    internal static HttpResponseMessage SseResponse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "text/event-stream")
    };

    private static async Task<IReadOnlyList<TextModelStreamEvent>> Collect(IAsyncEnumerable<TextModelStreamEvent> stream)
    {
        var result = new List<TextModelStreamEvent>();
        await foreach (var item in stream) result.Add(item);
        return result;
    }

    private static OllamaTextModelProvider CreateOllamaLengthFinishProvider(TimeSpan timeout, TimeProvider? clock = null, string reason = "length") =>
        new(new LocalModelProviderProfile(new Uri("http://127.0.0.1:11434/"), timeout), new DelegateHandler(request =>
            Task.FromResult(request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => Json("""{"models":[{"model":"chat","name":"Chat"}]}"""),
                "/api/show" => Json("""{"capabilities":["completion"]}"""),
                _ => StreamResponse("{\"message\":{\"content\":\"partial\"},\"done\":false}\n" +
                    "{\"message\":{\"content\":\"tail\"},\"done\":true,\"done_reason\":\"" + reason + "\"}\n")
            })), clock);

    internal sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        internal DelegateHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback)
            : this((request, _) => callback(request)) { }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            callback(request, cancellationToken);
    }

    private sealed class StubProvider(string providerId) : ITextModelProvider
    {
        public string ProviderId => providerId;
        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken) => Task.FromResult(new TextModelProviderStatus(true, 0));
        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TextModel>>([]);
        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield return new TextModelStreamCompleted();
        }
    }
}
