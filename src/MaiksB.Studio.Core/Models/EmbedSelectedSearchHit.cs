using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Models;

/// <summary>Safe outcome of embedding one explicitly selected, currently authorized search hit.</summary>
public enum EmbedSelectedSearchHitDisposition
{
    /// <summary>The selected revision was embedded and all final scope checks passed.</summary>
    Embedded,
    /// <summary>The hit no longer identifies the exact path and revision.</summary>
    Stale,
    /// <summary>The bounded source scan or provider could not safely complete.</summary>
    Unavailable,
    /// <summary>The workspace, owner, host scope, or current grant did not authorize the hit.</summary>
    NotAuthorized,
    /// <summary>The owner crossed its retirement boundary.</summary>
    OwnerRetired,
    /// <summary>The operation was cancelled.</summary>
    Cancelled,
    /// <summary>An expected provider or validation failure prevented an accepted result.</summary>
    Failed
}

/// <summary>One transient vector and its source offsets; document text is deliberately not returned.</summary>
public sealed record EmbeddedSearchHitSegment(int StartUtf16, int EndUtf16, IReadOnlyList<float> Vector);

/// <summary>Transient vectors for one selected document revision with exact provenance and no text snippets.</summary>
public sealed class EmbeddedSearchHitResult
{
    internal EmbeddedSearchHitResult(EmbedSelectedSearchHitDisposition disposition,
        OpenedSourceDocumentIdentity? identity = null, string? modelId = null, string? modelRevision = null,
        int dimensions = 0, IReadOnlyList<EmbeddedSearchHitSegment>? segments = null)
    {
        Disposition = disposition;
        Identity = identity;
        ModelId = modelId;
        ModelRevision = modelRevision;
        Dimensions = dimensions;
        Segments = segments ?? Array.Empty<EmbeddedSearchHitSegment>();
    }

    /// <summary>Gets the typed authorization and embedding outcome.</summary>
    public EmbedSelectedSearchHitDisposition Disposition { get; }
    /// <summary>Gets workspace/source/path/revision identity only after a successful final revalidation.</summary>
    public OpenedSourceDocumentIdentity? Identity { get; }
    /// <summary>Gets the exact explicitly selected model identifier after successful final revalidation.</summary>
    public string? ModelId { get; }
    /// <summary>Gets the explicit model revision label after successful final revalidation.</summary>
    public string? ModelRevision { get; }
    /// <summary>Gets the validated common vector dimension, or zero when no vector was produced.</summary>
    public int Dimensions { get; }
    /// <summary>Gets offset-bound vectors without returning document text or search snippets.</summary>
    public IReadOnlyList<EmbeddedSearchHitSegment> Segments { get; }
}

/// <summary>Embeds one selected search hit only while its workspace, grant, and document revision remain current.</summary>
/// <remarks>
/// This is a transient application use case. It performs a complete bound hit resolution before the provider,
/// then resolves the same hit again after the provider returns. The final checks are not atomic with future work.
/// </remarks>
public sealed class EmbedSelectedSearchHit(OpenSearchHit openSearchHit, ILocalEmbeddingProvider provider)
{
    /// <summary>Computes vectors for exactly one selected revision after pre-provider and post-provider revalidation.</summary>
    public async Task<EmbeddedSearchHitResult> ExecuteAsync(IWorkspaceSession session, IWorkspaceResources owner,
        string workspaceId, SearchHit hit, IReadOnlyCollection<SourceGrant> authorizedSourceScope,
        string modelId, string modelRevision, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(openSearchHit);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(hit);
        ArgumentNullException.ThrowIfNull(authorizedSourceScope);

        if (!OwnerIsUsable(session, owner)) return Empty(EmbedSelectedSearchHitDisposition.OwnerRetired);
        var initial = await ResolveAsync(session, owner, workspaceId, hit, authorizedSourceScope, cancellationToken)
            .ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested) return Empty(EmbedSelectedSearchHitDisposition.Cancelled);
        if (initial.Disposition != EmbedSelectedSearchHitDisposition.Embedded)
            return Empty(initial.Disposition);

        var beforeProvider = await ResolveAsync(session, owner, workspaceId, hit, authorizedSourceScope, cancellationToken)
            .ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested) return Empty(EmbedSelectedSearchHitDisposition.Cancelled);
        if (beforeProvider.Disposition != EmbedSelectedSearchHitDisposition.Embedded ||
            !SameIdentity(initial.Identity!, beforeProvider.Identity!))
            return Empty(beforeProvider.Disposition == EmbedSelectedSearchHitDisposition.Embedded
                ? EmbedSelectedSearchHitDisposition.Stale : beforeProvider.Disposition);
        if (!OwnerIsUsable(session, owner)) return Empty(EmbedSelectedSearchHitDisposition.OwnerRetired);

        DocumentEmbeddingResult embedded;
        try
        {
            embedded = await new EmbedDocument(provider).ExecuteAsync(WorkspaceId.Parse(workspaceId), hit.SourceId,
                beforeProvider.DocumentContent!, modelId, modelRevision, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Empty(EmbedSelectedSearchHitDisposition.Cancelled);
        }
        catch (EmbeddingProviderException)
        {
            return Empty(EmbedSelectedSearchHitDisposition.Unavailable);
        }

        if (cancellationToken.IsCancellationRequested) return Empty(EmbedSelectedSearchHitDisposition.Cancelled);
        if (!OwnerIsUsable(session, owner)) return Empty(EmbedSelectedSearchHitDisposition.OwnerRetired);
        var final = await ResolveAsync(session, owner, workspaceId, hit, authorizedSourceScope, cancellationToken)
            .ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested) return Empty(EmbedSelectedSearchHitDisposition.Cancelled);
        if (final.Disposition != EmbedSelectedSearchHitDisposition.Embedded ||
            !SameIdentity(initial.Identity!, final.Identity!))
            return Empty(final.Disposition == EmbedSelectedSearchHitDisposition.Embedded
                ? EmbedSelectedSearchHitDisposition.Stale : final.Disposition);
        if (!OwnerIsUsable(session, owner)) return Empty(EmbedSelectedSearchHitDisposition.OwnerRetired);

        var segments = embedded.Segments.Select(segment => new EmbeddedSearchHitSegment(segment.StartUtf16,
            segment.EndUtf16, Array.AsReadOnly(segment.Vector.ToArray()))).ToArray();
        return new EmbeddedSearchHitResult(EmbedSelectedSearchHitDisposition.Embedded, final.Identity,
            embedded.ModelId, embedded.ModelRevision, embedded.Dimensions, Array.AsReadOnly(segments));
    }

    private async Task<ResolvedHit> ResolveAsync(IWorkspaceSession session, IWorkspaceResources owner,
        string workspaceId, SearchHit hit, IReadOnlyCollection<SourceGrant> authorizedSourceScope,
        CancellationToken cancellationToken)
    {
        if (!OwnerIsUsable(session, owner)) return new(EmbedSelectedSearchHitDisposition.OwnerRetired);
        var opened = await openSearchHit.ExecuteAsync(session, workspaceId, hit, authorizedSourceScope, cancellationToken)
            .ConfigureAwait(false);
        if (!OwnerIsUsable(session, owner)) return new(EmbedSelectedSearchHitDisposition.OwnerRetired);
        if (cancellationToken.IsCancellationRequested) return new(EmbedSelectedSearchHitDisposition.Cancelled);
        if (opened.Disposition != OpenSearchHitDisposition.Opened || opened.Document is null ||
            opened.OpenedDocumentIdentity is null)
            return new(Map(opened.Disposition));
        return new(EmbedSelectedSearchHitDisposition.Embedded, opened.OpenedDocumentIdentity, opened.Document.Content);
    }

    private static bool OwnerIsUsable(IWorkspaceSession session, IWorkspaceResources owner) =>
        ReferenceEquals(session, owner.Session) && !owner.IsRetired && !owner.IsDisposed;

    private static bool SameIdentity(OpenedSourceDocumentIdentity left, OpenedSourceDocumentIdentity right) =>
        string.Equals(left.WorkspaceId, right.WorkspaceId, StringComparison.Ordinal) &&
        string.Equals(left.SourceId, right.SourceId, StringComparison.Ordinal) &&
        string.Equals(left.RelativePath, right.RelativePath, StringComparison.Ordinal) &&
        string.Equals(left.Revision, right.Revision, StringComparison.Ordinal);

    private static EmbedSelectedSearchHitDisposition Map(OpenSearchHitDisposition disposition) => disposition switch
    {
        OpenSearchHitDisposition.Stale => EmbedSelectedSearchHitDisposition.Stale,
        OpenSearchHitDisposition.NotAuthorized => EmbedSelectedSearchHitDisposition.NotAuthorized,
        OpenSearchHitDisposition.Cancelled => EmbedSelectedSearchHitDisposition.Cancelled,
        _ => EmbedSelectedSearchHitDisposition.Unavailable
    };

    private static EmbeddedSearchHitResult Empty(EmbedSelectedSearchHitDisposition disposition) => new(disposition);
    private sealed record ResolvedHit(EmbedSelectedSearchHitDisposition Disposition,
        OpenedSourceDocumentIdentity? Identity = null, string? DocumentContent = null);
}
