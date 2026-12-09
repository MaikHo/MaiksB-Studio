using System.Net;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Infrastructure.Models;
using Microsoft.Extensions.DependencyInjection;

namespace MaiksB.Studio.Tests;

public sealed class LocalTextModelProviderTests
{
    private static readonly LocalModelProviderProfile Profile = new(new Uri("http://127.0.0.1:11434/"), TimeSpan.FromSeconds(2));

    [Theory]
    [InlineData("http://example.invalid/")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("http://127.0.0.1:11434/api/")]
    [InlineData("http://user@127.0.0.1/")]
    public void ProfileRejectsUnapprovedEndpointShapes(string endpoint)
    {
        Assert.Throws<ArgumentException>(() => new LocalModelProviderProfile(new Uri(endpoint), TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void TransportDisablesProxyAndRedirects()
    {
        using var handler = LocalModelProviderHttpTransport.CreateHandler(TimeSpan.FromSeconds(1));
        Assert.False(handler.UseProxy);
        Assert.False(handler.AllowAutoRedirect);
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
            requestBody = await request.Content!.ReadAsStringAsync();
            return StreamResponse("{\"message\":{\"role\":\"assistant\",\"content\":\"hi\"},\"done\":false}\n" +
                "{\"message\":{\"content\":\"!\"},\"done\":true}\n");
        }));

        var events = await Collect(provider.StreamAsync("chat", "synthetic prompt", CancellationToken.None));

        Assert.Equal(new TextModelStreamEvent[] { new TextModelTextDelta("hi"), new TextModelTextDelta("!"), new TextModelStreamCompleted() }, events);
        using var body = JsonDocument.Parse(requestBody!);
        Assert.Equal("synthetic prompt", body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
    }

    [Fact]
    public async Task OllamaMidStreamErrorAndMissingDoneAreTypedFailuresWithoutCompletion()
    {
        using var errorProvider = new OllamaTextModelProvider(Profile, new DelegateHandler(_ => Task.FromResult(
            StreamResponse("{\"message\":{\"content\":\"partial\"},\"done\":false}\n" +
                "{\"error\":\"synthetic private detail\"}\n"))));
        var seen = new List<TextModelStreamEvent>();
        var failure = await Assert.ThrowsAsync<TextModelProviderException>(async () =>
        {
            await foreach (var item in errorProvider.StreamAsync("chat", "prompt", CancellationToken.None)) seen.Add(item);
        });
        Assert.Equal(TextModelProviderErrorKind.RequestRejected, failure.Kind);
        Assert.DoesNotContain("synthetic private detail", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(seen, item => item is TextModelStreamCompleted);

        using var incompleteProvider = new OllamaTextModelProvider(Profile, new DelegateHandler(_ => Task.FromResult(
            StreamResponse("{\"message\":{\"content\":\"partial\"},\"done\":false}\n"))));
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
            Assert.Equal(new[] { "input", "model", "stream" }, body.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
            Assert.Equal("synthetic", body.RootElement.GetProperty("input").GetString());
            Assert.Equal("local-chat", body.RootElement.GetProperty("model").GetString());
            Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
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

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage StreamResponse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/x-ndjson")
    };

    private static HttpResponseMessage SseResponse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "text/event-stream")
    };

    private static async Task<IReadOnlyList<TextModelStreamEvent>> Collect(IAsyncEnumerable<TextModelStreamEvent> stream)
    {
        var result = new List<TextModelStreamEvent>();
        await foreach (var item in stream) result.Add(item);
        return result;
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) : HttpMessageHandler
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
