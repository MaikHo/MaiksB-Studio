using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Tests;

public sealed class GenerateAnswerFromSelectedContextTests
{
    private const string Workspace = "synthetic-workspace";
    private const string Root = "/synthetic/source";
    private const string Source = "synthetic-source";
    private static readonly SourceGrant s_grant = new(Source, Root, true);
    private const string Body = "synthetic body: \"keep as data\"";

    [Fact]
    public async Task CoreEntryRevalidatesThenMapsOnlyRunOfferedReferencesSeparatelyFromAnswer()
    {
        var provider = new StubProvider(Response("A generated answer.", "unknown-key"));
        var approval = new RecordingApproval(_ => SelectedContextTransferApprovalDecision.Allow);
        var useCase = CreateUseCase(Body, provider, approval);

        var result = await useCase.ExecuteAsync(new GrantReader([s_grant]), Workspace, [Hit(Body)], [s_grant],
            "synthetic", "fixed-model", "synthetic question");

        Assert.Equal(SelectedAnswerStatus.Ready, result.Status);
        Assert.Equal("A generated answer.", result.AnswerText);
        Assert.True(result.AnswerTextIsUnverified);
        Assert.Empty(result.References);
        Assert.Equal("unknown-key", Assert.Single(result.UnmappedReferences).Key);
        Assert.Equal(1, approval.Calls);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(Workspace, approval.Context!.WorkspaceId);
        Assert.Equal("synthetic", approval.Context.ProviderId);
        Assert.Equal("fixed-model", approval.Context.ModelId);
        Assert.DoesNotContain(Body, JsonSerializer.Serialize(approval.Context));
        Assert.DoesNotContain("synthetic question", JsonSerializer.Serialize(approval.Context));
        var approvedSource = Assert.Single(approval.Context.Sources);
        Assert.Equal(Source, approvedSource.SourceId);
        Assert.Equal(DocumentRevision.Compute(Body), approvedSource.Revision);
        Assert.True(result.HasMissingEvidence);
        Assert.NotNull(provider.Prompt);
        Assert.InRange(Encoding.UTF8.GetByteCount(provider.Prompt!), 1, StreamTextModelRequest.MaximumPromptUtf8Bytes);
        using var prompt = JsonDocument.Parse(provider.Prompt!);
        var source = Assert.Single(prompt.RootElement.GetProperty("sources").EnumerateArray());
        Assert.Equal(Body, source.GetProperty("content").GetString());
        var offeredKey = source.GetProperty("key").GetString();
        Assert.StartsWith("r:", offeredKey);

        var secondProvider = new StubProvider(promptText =>
        {
            using var secondPrompt = JsonDocument.Parse(promptText);
            var secondKey = Assert.Single(secondPrompt.RootElement.GetProperty("sources").EnumerateArray())
                .GetProperty("key").GetString();
            return Response("Second answer.", secondKey!);
        });
        var second = await CreateUseCase(Body, secondProvider).ExecuteAsync(new GrantReader([s_grant]), Workspace,
            [Hit(Body)], [s_grant], "synthetic", "fixed-model", "synthetic question");
        using var secondPromptDocument = JsonDocument.Parse(secondProvider.Prompt!);
        var secondOfferedKey = Assert.Single(secondPromptDocument.RootElement.GetProperty("sources").EnumerateArray())
            .GetProperty("key").GetString();
        var mapped = Assert.Single(second.References);
        Assert.Equal(1, secondProvider.Calls);
        Assert.Equal(secondOfferedKey, mapped.Key);
        Assert.Equal(Workspace, mapped.Provenance.WorkspaceId);
        Assert.Equal(Source, mapped.Provenance.SourceId);
        Assert.Equal("notes/source.md", mapped.Provenance.RelativePath);
        Assert.Equal(DocumentRevision.Compute(Body), mapped.Provenance.Revision);
        Assert.False(second.HasMissingEvidence);
        Assert.True(second.AnswerTextIsUnverified);
        Assert.NotEqual(offeredKey, secondOfferedKey);
    }

    [Fact]
    public async Task HostDenialAfterSuccessfulRevalidationNeverCallsProvider()
    {
        var provider = new StubProvider(Response("must not escape"));
        var approval = new RecordingApproval(_ => SelectedContextTransferApprovalDecision.Deny);
        var reader = new GrantReader([s_grant]);

        var result = await CreateUseCase(Body, provider, approval).ExecuteAsync(reader, Workspace, [Hit(Body)],
            [s_grant], "synthetic", "fixed-model", "question");

        Assert.Equal(SelectedAnswerStatus.TransferNotApproved, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Empty(result.References);
        Assert.Equal(3, reader.ReadCount);
        Assert.Equal(1, approval.Calls);
        Assert.Equal(0, provider.Calls);
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("relocated")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("read-failed")]
    [InlineData("regranted")]
    [InlineData("format-changed")]
    public async Task GrantChangedDuringApprovalNeverCallsProvider(string change)
    {
        var grants = new List<SourceGrant> { s_grant };
        var reader = new GrantReader(grants);
        var provider = new StubProvider(Response("must not escape"));
        var approval = new RecordingApproval(_ =>
        {
            grants.Clear();
            if (change == "revoked") grants.Add(new(Source, Root, false));
            if (change == "relocated") grants.Add(new(Source, Root + "-other", true));
            if (change == "duplicate") grants.AddRange([s_grant, s_grant]);
            if (change == "read-failed") reader.FailRead = true;
            if (change == "regranted") grants.Add(s_grant with { Generation = s_grant.Generation + 1 });
            if (change == "format-changed") grants.Add(s_grant with { Formats = SourceFormats.MarkdownAndText });
            return SelectedContextTransferApprovalDecision.Allow;
        });
        var result = await CreateUseCase(Body, provider, approval).ExecuteAsync(reader, Workspace, [Hit(Body)],
            [s_grant], "synthetic", "fixed-model", "question");
        Assert.Equal(SelectedAnswerStatus.TransferNotApproved, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Empty(result.References);
        Assert.Equal(1, approval.Calls);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task CancellationDuringLateGrantReadbackNeverCallsProvider()
    {
        using var cancellation = new CancellationTokenSource();
        var reader = new GrantReader([s_grant]);
        var provider = new StubProvider(Response("must not escape"));
        var approval = new RecordingApproval(_ =>
        {
            reader.BeforeRead = cancellation.Cancel;
            return SelectedContextTransferApprovalDecision.Allow;
        });
        var result = await CreateUseCase(Body, provider, approval).ExecuteAsync(reader, Workspace, [Hit(Body)],
            [s_grant], "synthetic", "fixed-model", "question", cancellation.Token);
        Assert.Equal(SelectedAnswerStatus.Cancelled, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Equal(4, reader.ReadCount);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task WorkspaceSwitchOrStaleSelectedRouteCannotPassApproval()
    {
        var workspaceProvider = new StubProvider(Response("must not escape"));
        var workspaceReader = new GrantReader([s_grant]);
        var switchApproval = new RecordingApproval(_ =>
        {
            workspaceReader.WorkspaceId = "different-workspace";
            return SelectedContextTransferApprovalDecision.Allow;
        });
        var workspaceResult = await CreateUseCase(Body, workspaceProvider, switchApproval).ExecuteAsync(
            workspaceReader, Workspace, [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question");
        Assert.Equal(SelectedAnswerStatus.TransferNotApproved, workspaceResult.Status);
        Assert.Null(workspaceResult.AnswerText);
        Assert.Equal(0, workspaceProvider.Calls);

        var routeProvider = new StubProvider(Response("must not escape"));
        var routeApproval = new RecordingApproval(context =>
            context.ProviderId == "synthetic" && context.ModelId == "fixed-model"
                ? SelectedContextTransferApprovalDecision.Allow
                : SelectedContextTransferApprovalDecision.Deny);
        var routeResult = await CreateUseCase(Body, routeProvider, routeApproval).ExecuteAsync(
            new GrantReader([s_grant]), Workspace, [Hit(Body)], [s_grant], "synthetic", "stale-model", "question");
        Assert.Equal(SelectedAnswerStatus.TransferNotApproved, routeResult.Status);
        Assert.Null(routeResult.AnswerText);
        Assert.Equal(0, routeProvider.Calls);
    }

    [Fact]
    public async Task ApprovalExceptionOrCancellationReturnsCategoricalEmptyResultWithoutProviderCall()
    {
        var failedProvider = new StubProvider(Response("must not escape"));
        var throwingApproval = new RecordingApproval(_ => throw new InvalidOperationException("synthetic"));
        var failed = await CreateUseCase(Body, failedProvider, throwingApproval).ExecuteAsync(
            new GrantReader([s_grant]), Workspace, [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question");
        Assert.Equal(SelectedAnswerStatus.TransferApprovalFailed, failed.Status);
        Assert.Null(failed.AnswerText);
        Assert.Equal(0, failedProvider.Calls);

        using var cancellation = new CancellationTokenSource();
        var cancelledProvider = new StubProvider(Response("must not escape"));
        var cancellingApproval = new RecordingApproval(_ =>
        {
            cancellation.Cancel();
            return SelectedContextTransferApprovalDecision.Allow;
        });
        var cancelled = await CreateUseCase(Body, cancelledProvider, cancellingApproval).ExecuteAsync(
            new GrantReader([s_grant]), Workspace, [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question",
            cancellation.Token);
        Assert.Equal(SelectedAnswerStatus.Cancelled, cancelled.Status);
        Assert.Null(cancelled.AnswerText);
        Assert.Equal(0, cancelledProvider.Calls);
    }

    [Fact]
    public async Task DefaultOrUndefinedApprovalDecisionNeverCallsProvider()
    {
        foreach (var decision in new[]
                 {
                     default(SelectedContextTransferApprovalDecision),
                     (SelectedContextTransferApprovalDecision)int.MaxValue
                 })
        {
            var provider = new StubProvider(Response("must not escape"));
            var approval = new RecordingApproval(_ => decision);

            var result = await CreateUseCase(Body, provider, approval).ExecuteAsync(
                new GrantReader([s_grant]), Workspace, [Hit(Body)], [s_grant],
                "synthetic", "fixed-model", "question");

            Assert.Equal(SelectedAnswerStatus.TransferNotApproved, result.Status);
            Assert.Null(result.AnswerText);
            Assert.Empty(result.References);
            Assert.Equal(1, approval.Calls);
            Assert.Equal(0, provider.Calls);
        }
    }

    [Fact]
    public async Task RejectedStaleOrRevokedContextNeverCallsTheModel()
    {
        var provider = new StubProvider(Response("Should not be returned."));
        var useCase = CreateUseCase("changed source", provider);

        var result = await useCase.ExecuteAsync(new GrantReader([s_grant]), Workspace, [Hit(Body)], [s_grant],
            "synthetic", "fixed-model", "question");

        Assert.Equal(SelectedAnswerStatus.Rejected, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Equal(0, provider.Calls);

        var revokedProvider = new StubProvider(Response("Should not be returned."));
        var revoked = await CreateUseCase(Body, revokedProvider).ExecuteAsync(new GrantReader([]), Workspace,
            [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question");
        Assert.Equal(SelectedAnswerStatus.Rejected, revoked.Status);
        Assert.Equal(0, revokedProvider.Calls);
    }

    [Fact]
    public async Task OversizedQuestionIsRejectedBeforeGrantReadsOrSourceScanning()
    {
        var tooManyUtf16Characters = new string('q', StreamTextModelRequest.MaximumPromptUtf8Bytes + 1);
        await AssertQuestionRejectedBeforeReads(tooManyUtf16Characters);

        var withinUtf16LimitButOverUtf8Budget = string.Concat(Enumerable.Repeat("🧪", 4_097));
        Assert.InRange(withinUtf16LimitButOverUtf8Budget.Length, 1, StreamTextModelRequest.MaximumPromptUtf8Bytes);
        Assert.True(Encoding.UTF8.GetByteCount(withinUtf16LimitButOverUtf8Budget) > StreamTextModelRequest.MaximumPromptUtf8Bytes);
        await AssertQuestionRejectedBeforeReads(withinUtf16LimitButOverUtf8Budget);
    }

    [Fact]
    public async Task CompleteUtf8JsonPromptBoundIncludesEscapingAndQuestionBeforeProviderCall()
    {
        var provider = new StubProvider(Response("answer"));
        var useCase = CreateUseCase("body", provider);
        var question = string.Concat(Enumerable.Repeat("🧪", 5_000));

        var result = await useCase.ExecuteAsync(new GrantReader([s_grant]), Workspace, [Hit("body")], [s_grant],
            "synthetic", "fixed-model", question);

        Assert.Equal(SelectedAnswerStatus.Rejected, result.Status);
        Assert.Equal(0, provider.Calls);
        Assert.Null(result.AnswerText);

        var escapedProvider = new StubProvider(Response("answer"));
        var escapeworthy = new string('"', 8_000);
        var escaped = await CreateUseCase(escapeworthy, escapedProvider).ExecuteAsync(new GrantReader([s_grant]),
            Workspace, [Hit(escapeworthy)], [s_grant], "synthetic", "fixed-model", "question");
        Assert.Equal(SelectedAnswerStatus.Rejected, escaped.Status);
        Assert.Equal(0, escapedProvider.Calls);
    }

    [Fact]
    public async Task PartialGeneratedTextIsNotReportedWhenModelFailsOrIsCancelled()
    {
        var failedProvider = new StubProvider(new TextModelTextDelta("partial"),
            new TextModelProviderException(TextModelProviderErrorKind.TimedOut));
        var failed = await CreateUseCase(Body, failedProvider).ExecuteAsync(new GrantReader([s_grant]), Workspace,
            [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question");
        Assert.Equal(SelectedAnswerStatus.ModelFailed, failed.Status);
        Assert.Equal(TextModelProviderErrorKind.TimedOut, failed.FailureKind);
        Assert.Null(failed.AnswerText);

        using var cancellation = new CancellationTokenSource();
        var cancelledProvider = new StubProvider(new TextModelTextDelta("partial"), cancelAfterFirstDelta: cancellation);
        var cancelled = await CreateUseCase(Body, cancelledProvider).ExecuteAsync(new GrantReader([s_grant]), Workspace,
            [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question", cancellation.Token);
        Assert.Equal(SelectedAnswerStatus.Cancelled, cancelled.Status);
        Assert.Null(cancelled.AnswerText);
        Assert.Empty(cancelled.References);

        using var alreadyCancelled = new CancellationTokenSource();
        alreadyCancelled.Cancel();
        var noCallProvider = new StubProvider(Response("Should not run."));
        var noCall = await CreateUseCase(Body, noCallProvider).ExecuteAsync(new GrantReader([s_grant]), Workspace,
            [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question", alreadyCancelled.Token);
        Assert.Equal(SelectedAnswerStatus.Cancelled, noCall.Status);
        Assert.Equal(0, noCallProvider.Calls);
    }

    [Fact]
    public async Task InvalidOutputIsSeparateAndNoModelProducedPathBecomesVerifiedProvenance()
    {
        var provider = new StubProvider("not-json");
        var result = await CreateUseCase(Body, provider).ExecuteAsync(new GrantReader([s_grant]), Workspace,
            [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question");
        Assert.Equal(SelectedAnswerStatus.InvalidModelResponse, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Empty(result.References);
    }

    [Fact]
    public async Task InvalidTextEncodingAndEmptyOrWhitespaceAnswersAreRejectedWithoutSuccess()
    {
        var invalidUtf16Response = "{\"answer\":\"" + '\uD800' + "\",\"references\":[]}";
        var escapedInvalidUtf16Response = "{\"answer\":\"\\uD800\",\"references\":[]}";
        var responses = new[]
        {
            Response(string.Empty),
            Response(" \t\r\n "),
            invalidUtf16Response,
            escapedInvalidUtf16Response
        };

        foreach (var response in responses)
        {
            var provider = new StubProvider(response);
            var result = await CreateUseCase(Body, provider).ExecuteAsync(new GrantReader([s_grant]), Workspace,
                [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question");
            Assert.Equal(SelectedAnswerStatus.InvalidModelResponse, result.Status);
            Assert.Null(result.AnswerText);
            Assert.Empty(result.References);
        }
    }

    [Theory]
    [InlineData("""{"answer":"first","answer":"second","references":[]}""")]
    [InlineData("""{"answer":"first","ans\u0077er":"second","references":[]}""")]
    [InlineData("""{"answer":"answer","references":["unoffered"],"references":[]}""")]
    public async Task AmbiguousModelEnvelopeIsRejected(string response)
    {
        var provider = new StubProvider(response);
        var result = await CreateUseCase(Body, provider).ExecuteAsync(new GrantReader([s_grant]), Workspace,
            [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question");
        Assert.Equal(SelectedAnswerStatus.InvalidModelResponse, result.Status);
        Assert.Null(result.AnswerText);
        Assert.Empty(result.References);
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("regranted")]
    [InlineData("duplicate")]
    [InlineData("read-failed")]
    [InlineData("workspace-changed")]
    [InlineData("cancelled")]
    public async Task AuthorityChangedDuringGenerationDoesNotExposeCompletedAnswer(string change)
    {
        var grants = new List<SourceGrant> { s_grant };
        var reader = new GrantReader(grants);
        using var cancellation = new CancellationTokenSource();
        var provider = new StubProvider(prompt =>
        {
            using var document = JsonDocument.Parse(prompt);
            var key = document.RootElement.GetProperty("sources")[0].GetProperty("key").GetString()!;
            switch (change)
            {
                case "revoked": grants.Clear(); break;
                case "regranted": grants[0] = s_grant with { Generation = s_grant.Generation + 1 }; break;
                case "duplicate": grants.Add(s_grant with { Generation = s_grant.Generation + 1 }); break;
                case "read-failed": reader.FailRead = true; break;
                case "workspace-changed": reader.WorkspaceId = "different-workspace"; break;
                case "cancelled": reader.BeforeRead = cancellation.Cancel; break;
            }
            return Response("complete response", key);
        });
        var result = await CreateUseCase(Body, provider).ExecuteAsync(reader, Workspace,
            [Hit(Body)], [s_grant], "synthetic", "fixed-model", "question", cancellation.Token);
        Assert.Equal(change == "cancelled" ? SelectedAnswerStatus.Cancelled : SelectedAnswerStatus.ResultNotAuthorized,
            result.Status);
        Assert.Null(result.AnswerText);
        Assert.Empty(result.References);
        Assert.Equal(1, provider.Calls);
    }

    private static async Task AssertQuestionRejectedBeforeReads(string question)
    {
        var scanner = new SyntheticScanner(Body);
        var reader = new GrantReader([s_grant]);
        var provider = new StubProvider(Response("Should not run."));
        var useCase = new GenerateAnswerFromSelectedContext(
            new BuildSelectedRetrievalContext(new OpenSearchHit(scanner)),
            new StreamTextModelRequest(new TextModelProviderCatalog([provider])),
            new RecordingApproval(_ => SelectedContextTransferApprovalDecision.Allow));

        var result = await useCase.ExecuteAsync(reader, Workspace, [Hit(Body)], [s_grant],
            "synthetic", "fixed-model", question);

        Assert.Equal(SelectedAnswerStatus.Rejected, result.Status);
        Assert.Equal(0, reader.ReadCount);
        Assert.Equal(0, scanner.Calls);
        Assert.Equal(0, provider.Calls);
    }

    private static GenerateAnswerFromSelectedContext CreateUseCase(string currentContent, StubProvider provider,
        RecordingApproval? approval = null)
    {
        var scanner = new SyntheticScanner(currentContent);
        var context = new BuildSelectedRetrievalContext(new OpenSearchHit(scanner));
        var request = new StreamTextModelRequest(new TextModelProviderCatalog([provider]));
        return new GenerateAnswerFromSelectedContext(context, request,
            approval ?? new RecordingApproval(_ => SelectedContextTransferApprovalDecision.Allow));
    }

    private static SearchHit Hit(string content) => new(Workspace, Source, "notes/source.md",
        DocumentRevision.Compute(content), "not used");

    private static string Response(string answer, params string[] references) => JsonSerializer.Serialize(new { answer, references });

    private sealed class GrantReader(IReadOnlyList<SourceGrant> grants) : IWorkspaceSourceGrantReader
    {
        public string WorkspaceId { get; set; } = Workspace;
        public int ReadCount { get; private set; }
        public bool FailRead { get; set; }
        public Action? BeforeRead { get; set; }
        public Task<IReadOnlyList<SourceGrant>> ReadSourceGrantsAsync(string workspaceId, CancellationToken cancellationToken)
        {
            ReadCount++;
            BeforeRead?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            if (FailRead) throw new InvalidOperationException("synthetic late read failure");
            return Task.FromResult<IReadOnlyList<SourceGrant>>(workspaceId == Workspace ? grants : []);
        }
    }

    private sealed class RecordingApproval(
        Func<SelectedContextTransferApprovalContext, SelectedContextTransferApprovalDecision>? decide = null)
        : ISelectedContextTransferApproval
    {
        public int Calls { get; private set; }
        public SelectedContextTransferApprovalContext? Context { get; private set; }

        public ValueTask<SelectedContextTransferApprovalDecision> DecideAsync(
            SelectedContextTransferApprovalContext context, CancellationToken cancellationToken)
        {
            Calls++;
            Context = context;
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(decide?.Invoke(context) ?? SelectedContextTransferApprovalDecision.Deny);
        }
    }

    private sealed class SyntheticScanner(string content) : IMarkdownSourceScanner
    {
        public int Calls { get; private set; }
        public Task<MarkdownScanResult> ScanAsync(string root, CancellationToken cancellationToken = default,
            IProgress<string>? inspectedEntries = null)
        {
            Calls++;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new MarkdownScanResult(ScanStatus.Complete,
                [new MarkdownDocument("notes/source.md", content)], SourcePath: Root));
        }
    }

    private sealed class StubProvider : ITextModelProvider
    {
        private readonly TextModelStreamEvent[] _events;
        private readonly CancellationTokenSource? _cancelAfterFirstDelta;
        private readonly Func<string, string>? _responseFromPrompt;
        public StubProvider(string response) : this(new TextModelTextDelta(response), new TextModelStreamCompleted()) { }
        public StubProvider(Func<string, string> responseFromPrompt)
        {
            _events = [];
            _responseFromPrompt = responseFromPrompt;
        }
        public StubProvider(params TextModelStreamEvent[] events) => _events = events;
        public StubProvider(TextModelStreamEvent first, Exception failure) => _events = [first, new FailureEvent(failure)];
        public StubProvider(TextModelStreamEvent first, TextModelStreamCompleted final) => _events = [first, final];
        public StubProvider(TextModelTextDelta delta, CancellationTokenSource cancelAfterFirstDelta)
        {
            _events = [delta, new TextModelStreamCompleted()];
            _cancelAfterFirstDelta = cancelAfterFirstDelta;
        }
        public string ProviderId => "synthetic";
        public int Calls { get; private set; }
        public string? Prompt { get; private set; }
        public Task<TextModelProviderStatus> CheckConnectionAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new TextModelProviderStatus(true, 1));
        public Task<IReadOnlyList<TextModel>> ListModelsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TextModel>>([new TextModel("fixed-model", "Synthetic")]);
        public async IAsyncEnumerable<TextModelStreamEvent> StreamAsync(string modelId, string prompt,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Calls++;
            Prompt = prompt;
            if (_responseFromPrompt is not null)
            {
                yield return new TextModelTextDelta(_responseFromPrompt(prompt));
                yield return new TextModelStreamCompleted();
                yield break;
            }
            foreach (var item in _events)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (item is FailureEvent failure) throw failure.Error;
                yield return item;
                if (item is TextModelTextDelta && _cancelAfterFirstDelta is not null)
                    _cancelAfterFirstDelta.Cancel();
            }
        }
    }

    private sealed record FailureEvent(Exception Error) : TextModelStreamEvent;
}
