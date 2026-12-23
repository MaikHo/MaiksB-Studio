using System.Net;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Infrastructure.Models;

namespace MaiksB.Studio.Tests;

[Trait("Suite", "Integration")]
public sealed class LocalEmbeddingProbeTests
{
    private static readonly LocalModelProviderProfile Profile =
        new(new Uri("http://127.0.0.1:11434/"), TimeSpan.FromSeconds(2));

    [Fact]
    public async Task CasebookProbeUsesOllamaEmbedProtocolAndValidatesItsVectors()
    {
        var requests = new List<(string Method, string Path, string Body)>();
        using var adapter = new OllamaEmbeddingAdapter(Profile, new DelegateHandler(async (request, token) =>
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(token);
            requests.Add((request.Method.Method, request.RequestUri!.AbsolutePath, body));
            return request.RequestUri.AbsolutePath switch
            {
                "/api/tags" => Json("""{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest"}]}"""),
                "/api/show" => Json("""{"capabilities":["embedding"]}"""),
                "/api/embed" => Json("""{"model":"embeddinggemma:latest","embeddings":[[0.25,-0.5,1],[2,3,4]]}"""),
                _ => throw new InvalidOperationException("Unexpected in-process request.")
            };
        }));

        var result = await new LocalEmbeddingProbe(adapter).ExecuteAsync("embeddinggemma:latest",
            ["synthetic alpha", "synthetic beta"], dimensions: 3);

        Assert.Equal("embeddinggemma:latest", result.ModelId);
        Assert.Equal(3, result.Dimensions);
        Assert.Equal(2, result.Vectors.Count);
        Assert.Equal(new[] { 0.25f, -0.5f, 1f }, result.Vectors[0]);
        Assert.Equal(new[] { 2f, 3f, 4f }, result.Vectors[1]);
        Assert.Equal(new[] { "/api/tags", "/api/show", "/api/embed" }, requests.Select(request => request.Path));
        Assert.Equal(new[] { "GET", "POST", "POST" }, requests.Select(request => request.Method));

        using var showBody = JsonDocument.Parse(requests[1].Body);
        Assert.Equal("embeddinggemma:latest", showBody.RootElement.GetProperty("model").GetString());
        using var embedBody = JsonDocument.Parse(requests[2].Body);
        Assert.Equal("embeddinggemma:latest", embedBody.RootElement.GetProperty("model").GetString());
        Assert.False(embedBody.RootElement.GetProperty("truncate").GetBoolean());
        Assert.Equal(3, embedBody.RootElement.GetProperty("dimensions").GetInt32());
        Assert.Equal(new[] { "synthetic alpha", "synthetic beta" },
            embedBody.RootElement.GetProperty("input").EnumerateArray().Select(input => input.GetString()));
    }

    [Fact]
    public async Task AdapterAllowsUnknownDuplicateProperties()
    {
        using var adapter = new OllamaEmbeddingAdapter(Profile, new DelegateHandler((request, _) =>
        {
            var body = request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => """{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest","extension":1,"extension":2}],"extension":true,"extension":false}""",
                "/api/show" => """{"capabilities":["embedding"],"extension":1,"extension":2}""",
                "/api/embed" => """{"model":"embeddinggemma:latest","embeddings":[[1,2,3]],"extension":1,"extension":2}""",
                _ => throw new InvalidOperationException("Unexpected in-process request.")
            };
            return Task.FromResult(Json(body));
        }));

        var result = await new LocalEmbeddingProbe(adapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"], dimensions: 3);

        Assert.Single(result.Vectors);
        Assert.Equal(new[] { 1f, 2f, 3f }, result.Vectors[0]);
    }

    [Theory]
    [InlineData("tags-models", 0)]
    [InlineData("tags-model", 0)]
    [InlineData("tags-escaped-model", 0)]
    [InlineData("tags-name", 0)]
    [InlineData("tags-remote", 0)]
    [InlineData("show-capabilities", 0)]
    [InlineData("show-remote", 0)]
    [InlineData("embed-model", 1)]
    [InlineData("embed-embeddings", 1)]
    public async Task AdapterRejectsDuplicateKnownResponseProperties(string scenario, int expectedEmbedCalls)
    {
        var embedCalls = 0;
        using var adapter = new OllamaEmbeddingAdapter(Profile, new DelegateHandler((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/tags")
            {
                var body = scenario switch
                {
                    "tags-models" => """{"models":[],"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest"}]}""",
                    "tags-model" => """{"models":[{"model":"other","model":"embeddinggemma:latest","name":"embeddinggemma:latest"}]}""",
                    "tags-escaped-model" => """{"models":[{"m\u006fdel":"other","model":"embeddinggemma:latest","name":"embeddinggemma:latest"}]}""",
                    "tags-name" => """{"models":[{"model":"embeddinggemma:latest","name":"other","name":"embeddinggemma:latest"}]}""",
                    "tags-remote" => """{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest","remote_model":null,"remote_model":null}]}""",
                    _ => """{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest"}]}"""
                };
                return Task.FromResult(Json(body));
            }
            if (path == "/api/show")
            {
                var body = scenario switch
                {
                    "show-capabilities" => """{"capabilities":["completion"],"capabilities":["embedding"]}""",
                    "show-remote" => """{"capabilities":["embedding"],"remote_host":"first","remote_host":"second"}""",
                    _ => """{"capabilities":["embedding"]}"""
                };
                return Task.FromResult(Json(body));
            }

            embedCalls++;
            var embedBody = scenario switch
            {
                "embed-model" => """{"model":"other","model":"embeddinggemma:latest","embeddings":[[1,2,3]]}""",
                "embed-embeddings" => """{"model":"embeddinggemma:latest","embeddings":[],"embeddings":[[1,2,3]]}""",
                _ => """{"model":"embeddinggemma:latest","embeddings":[[1,2,3]]}"""
            };
            return Task.FromResult(Json(embedBody));
        }));

        var error = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            new LocalEmbeddingProbe(adapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"], dimensions: 3));

        Assert.Equal(EmbeddingProviderErrorKind.InvalidResponse, error.Kind);
        Assert.Equal(expectedEmbedCalls, embedCalls);
    }

    [Theory]
    [InlineData("tags-root", @"\ud800", 0)]
    [InlineData("tags-root", @"\udfff", 0)]
    [InlineData("tags-model", @"\ud800", 0)]
    [InlineData("tags-model", @"\udfff", 0)]
    [InlineData("show", @"\ud800", 0)]
    [InlineData("show", @"\udfff", 0)]
    [InlineData("embed", @"\ud800", 1)]
    [InlineData("embed", @"\udfff", 1)]
    public async Task AdapterMapsIsolatedSurrogatePropertyNamesToInvalidResponse(
        string phase,
        string escapedName,
        int expectedEmbedCalls)
    {
        var embedCalls = 0;
        using var adapter = new OllamaEmbeddingAdapter(Profile, new DelegateHandler((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            var malformedProperty = "\"" + escapedName + "\":true";
            if (path == "/api/tags")
            {
                var tags = phase switch
                {
                    "tags-root" => "{" + malformedProperty +
                        ",\"models\":[{\"model\":\"embeddinggemma:latest\",\"name\":\"embeddinggemma:latest\"}]}",
                    "tags-model" => "{\"models\":[{" + malformedProperty +
                        ",\"model\":\"embeddinggemma:latest\",\"name\":\"embeddinggemma:latest\"}]}",
                    _ => """{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest"}]}"""
                };
                return Task.FromResult(Json(tags));
            }
            if (path == "/api/show")
            {
                var show = phase == "show"
                    ? "{" + malformedProperty + ",\"capabilities\":[\"embedding\"]}"
                    : """{"capabilities":["embedding"]}""";
                return Task.FromResult(Json(show));
            }

            embedCalls++;
            var embed = phase == "embed"
                ? "{\"model\":\"embeddinggemma:latest\",\"embeddings\":[[1,2,3]]," + malformedProperty + "}"
                : """{"model":"embeddinggemma:latest","embeddings":[[1,2,3]]}""";
            return Task.FromResult(Json(embed));
        }));

        var error = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            new LocalEmbeddingProbe(adapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"], dimensions: 3));

        Assert.Equal(EmbeddingProviderErrorKind.InvalidResponse, error.Kind);
        Assert.Equal("The local embedding provider returned an invalid response.", error.Message);
        Assert.Equal(expectedEmbedCalls, embedCalls);
    }

    [Fact]
    public async Task AdapterAllowsWellFormedSupplementaryAndLiteralReplacementExtensionNames()
    {
        using var adapter = new OllamaEmbeddingAdapter(Profile, new DelegateHandler((request, _) =>
        {
            var body = request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => """{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest","ext-\ud83d\ude00":1,"ext-�":2}],"ext-\ud83d\ude00":true,"ext-�":false}""",
                "/api/show" => """{"capabilities":["embedding"],"ext-\ud83d\ude00":1,"ext-�":2}""",
                "/api/embed" => """{"model":"embeddinggemma:latest","embeddings":[[1,2,3]],"ext-\ud83d\ude00":1,"ext-�":2}""",
                _ => throw new InvalidOperationException("Unexpected in-process request.")
            };
            return Task.FromResult(Json(body));
        }));

        var result = await new LocalEmbeddingProbe(adapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"], dimensions: 3);

        Assert.Single(result.Vectors);
        Assert.Equal(new[] { 1f, 2f, 3f }, result.Vectors[0]);
    }

    [Theory]
    [InlineData("""{"model":"other","embeddings":[[1,2,3]]}""", EmbeddingProviderErrorKind.InvalidResponse)]
    [InlineData("""{"model":"embeddinggemma:latest","embeddings":[]}""", EmbeddingProviderErrorKind.InvalidResponse)]
    [InlineData("""{"model":"embeddinggemma:latest","embeddings":[[1,2]]}""", EmbeddingProviderErrorKind.InvalidResponse)]
    [InlineData("""{"model":"embeddinggemma:latest","embeddings":[[1,2,3],[4,5,6]]}""", EmbeddingProviderErrorKind.InvalidResponse)]
    [InlineData("""{"model":"embeddinggemma:latest","embeddings":[[1,2,3.4e39]]}""", EmbeddingProviderErrorKind.InvalidResponse)]
    public async Task AdapterRejectsMismatchedModelCountDimensionAndNonFiniteResponses(string body,
        EmbeddingProviderErrorKind expected)
    {
        using var adapter = CreateAdapter(_ => Json(body));

        var error = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            new LocalEmbeddingProbe(adapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"], dimensions: 3));

        Assert.Equal(expected, error.Kind);
    }

    [Theory]
    [InlineData("tags", EmbeddingProviderErrorKind.ModelNotLocal)]
    [InlineData("show", EmbeddingProviderErrorKind.ModelNotLocal)]
    [InlineData("unknown", EmbeddingProviderErrorKind.ModelUnavailable)]
    public async Task OllamaEmbeddingModelMustBeInstalledClassifiedLocalAndExposeEmbeddingCapability(
        string scenario,
        EmbeddingProviderErrorKind expected)
    {
        var embedCalls = 0;
        using var adapter = new OllamaEmbeddingAdapter(Profile, new DelegateHandler((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/tags")
            {
                var tags = scenario == "unknown"
                    ? """{"models":[{"model":"another","name":"another"}]}"""
                    : scenario == "tags"
                        ? """{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest","remote_model":null}]}"""
                        : """{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest"}]}""";
                return Task.FromResult(Json(tags));
            }
            if (request.RequestUri.AbsolutePath == "/api/show")
                return Task.FromResult(Json("""{"capabilities":["embedding"],"remote_host":"ollama.example"}"""));
            embedCalls++;
            return Task.FromResult(Json("{}"));
        }));

        var error = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            new LocalEmbeddingProbe(adapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"]));

        Assert.Equal(expected, error.Kind);
        Assert.Equal(0, embedCalls);
    }

    [Fact]
    public async Task UnsupportedCapabilityStopsBeforeEmbeddingAndRedirectIsRejected()
    {
        var embedCalls = 0;
        using var adapter = new OllamaEmbeddingAdapter(Profile, new DelegateHandler((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/tags")
                return Task.FromResult(Json("""{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest"}]}"""));
            if (request.RequestUri.AbsolutePath == "/api/show")
                return Task.FromResult(Json("""{"capabilities":["completion"]}"""));
            embedCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://example.invalid/api/embed") }
            });
        }));

        var error = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            new LocalEmbeddingProbe(adapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"]));

        Assert.Equal(EmbeddingProviderErrorKind.ModelNotLocal, error.Kind);
        Assert.Equal(0, embedCalls);

        var redirected = 0;
        using var redirectAdapter = new OllamaEmbeddingAdapter(Profile, new DelegateHandler((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/tags")
                return Task.FromResult(Json("""{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest"}]}"""));
            if (request.RequestUri.AbsolutePath == "/api/show")
                return Task.FromResult(Json("""{"capabilities":["embedding"]}"""));
            redirected++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://example.invalid/api/embed") }
            });
        }));
        var redirectError = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            new LocalEmbeddingProbe(redirectAdapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"]));
        Assert.Equal(EmbeddingProviderErrorKind.RequestRejected, redirectError.Kind);
        Assert.Equal(1, redirected);
    }

    [Fact]
    public async Task AdapterRejectsDifferentVectorLengthsWithinOneBatch()
    {
        using var adapter = CreateAdapter(_ => Json("""{"model":"embeddinggemma:latest","embeddings":[[1,2,3],[4,5]]}"""));

        var error = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            new LocalEmbeddingProbe(adapter).ExecuteAsync("embeddinggemma:latest", ["synthetic one", "synthetic two"]));

        Assert.Equal(EmbeddingProviderErrorKind.InvalidResponse, error.Kind);
    }

    [Fact]
    public async Task ProbeRejectsProviderResultReturnedAfterCallerCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var probe = new LocalEmbeddingProbe(new CancellingEmbeddingProvider(cancellation));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            probe.ExecuteAsync("synthetic-model", ["synthetic input"], cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task InputAndBatchLimitsRejectBeforeAnyHandlerCall()
    {
        var calls = 0;
        using var adapter = new OllamaEmbeddingAdapter(Profile, new DelegateHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(Json("{}"));
        }));
        var probe = new LocalEmbeddingProbe(adapter);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            probe.ExecuteAsync("embeddinggemma:latest", [new string('x', EmbeddingProbeRequest.MaximumInputBytes + 1)]));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            probe.ExecuteAsync("embeddinggemma:latest", Enumerable.Repeat("synthetic", EmbeddingProbeRequest.MaximumInputCount + 1).ToArray()));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            probe.ExecuteAsync("embeddinggemma:latest", Enumerable.Repeat(new string('x', 60 * 1024), 5).ToArray()));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            probe.ExecuteAsync("embeddinggemma:latest", ["synthetic"], dimensions: EmbeddingProbeRequest.MaximumDimensions + 1));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task CancellationAndTimeoutRemainDistinctAndResponseBytesAreBounded()
    {
        using (var cancelledAdapter = new OllamaEmbeddingAdapter(Profile, new DelegateHandler(async (_, token) =>
               {
                   await Task.Delay(Timeout.InfiniteTimeSpan, token);
                   return Json("{}");
               })))
        using (var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(25)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new LocalEmbeddingProbe(cancelledAdapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"],
                    cancellationToken: cancellation.Token));
        }

        using (var timeoutAdapter = new OllamaEmbeddingAdapter(
                   new LocalModelProviderProfile(Profile.BaseAddress, TimeSpan.FromMilliseconds(25)),
                   new DelegateHandler(async (_, token) =>
                   {
                       await Task.Delay(Timeout.InfiniteTimeSpan, token);
                       return Json("{}");
                   })))
        {
            var timeout = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
                new LocalEmbeddingProbe(timeoutAdapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"]));
            Assert.Equal(EmbeddingProviderErrorKind.TimedOut, timeout.Kind);
        }

        using var oversizedAdapter = CreateAdapter(_ => Json(new string(' ', LocalModelProviderHttpTransport.MaxJsonResponseBytes + 1)));
        var oversized = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            new LocalEmbeddingProbe(oversizedAdapter).ExecuteAsync("embeddinggemma:latest", ["synthetic"]));
        Assert.Equal(EmbeddingProviderErrorKind.ResponseLimitExceeded, oversized.Kind);
    }

    [Fact]
    public void SharedTransportKeepsProxyAndRedirectDisabled()
    {
        using var handler = LocalModelProviderHttpTransport.CreateHandler(TimeSpan.FromSeconds(1));

        Assert.False(handler.UseProxy);
        Assert.False(handler.AllowAutoRedirect);
    }

    private static OllamaEmbeddingAdapter CreateAdapter(Func<HttpRequestMessage, HttpResponseMessage> embedResponse) =>
        new(Profile, new DelegateHandler((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/api/tags" => Json("""{"models":[{"model":"embeddinggemma:latest","name":"embeddinggemma:latest"}]}"""),
            "/api/show" => Json("""{"capabilities":["embedding"]}"""),
            "/api/embed" => embedResponse(request),
            _ => throw new InvalidOperationException("Unexpected in-process request.")
        })));

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class DelegateHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => send(request, cancellationToken);
    }

    private sealed class CancellingEmbeddingProvider(CancellationTokenSource cancellation) : ILocalEmbeddingProvider
    {
        public Task<EmbeddingModelResponse> GenerateAsync(EmbeddingProbeRequest request,
            CancellationToken cancellationToken)
        {
            cancellation.Cancel();
            IReadOnlyList<IReadOnlyList<float>> vectors = new IReadOnlyList<float>[] { new float[] { 0.25f, -0.5f } };
            return Task.FromResult(new EmbeddingModelResponse(request.ModelId, vectors));
        }
    }
}
