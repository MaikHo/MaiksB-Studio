using System.Text;
using MaiksB.Studio.Core.Search;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Models;

/// <summary>Exact provenance of a bounded derived vector entry. This value confers no source access.</summary>
public sealed record EmbeddingCacheKey(string WorkspaceId, string SourceId, string RelativePath,
    string Revision, long GrantGeneration, SourceFormats Formats, string ModelId, string ModelRevision, int Dimensions)
{
    internal static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Checks bounded canonical keys and exact caller-supplied model provenance.</summary>
    public bool IsValid()
    {
        if (!MaiksB.Studio.Core.Workspaces.WorkspaceId.TryParse(WorkspaceId, out _) ||
            !MaiksB.Studio.Core.Workspaces.WorkspaceId.TryParse(SourceId, out _) || GrantGeneration < 0 ||
            !Enum.IsDefined(Formats) || !IsValidProfile(ModelId, ModelRevision, Dimensions) ||
            Revision is not { Length: 64 } || !Revision.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ||
            !SourceDocumentPathRules.TryCanonicalizeNativeScanPath(RelativePath, out _) ||
            RelativePath.Length > 1024) return false;
        try
        {
            return StrictUtf8.GetByteCount(RelativePath) <= 4096;
        }
        catch (EncoderFallbackException) { return false; }
    }

    /// <summary>Validates an explicit bounded cache profile without claiming provider attestation.</summary>
    public static bool IsValidProfile(string modelId, string modelRevision, int dimensions)
    {
        if (dimensions is < 1 or > EmbeddingProbeRequest.MaximumDimensions ||
            string.IsNullOrWhiteSpace(modelId) || string.IsNullOrWhiteSpace(modelRevision) ||
            modelId.Any(char.IsControl) || modelRevision.Any(char.IsControl)) return false;
        try { return StrictUtf8.GetByteCount(modelId) <= 512 && StrictUtf8.GetByteCount(modelRevision) <= 512; }
        catch (EncoderFallbackException) { return false; }
    }

    /// <summary>Checks exact grant generation and source binding, not merely the enabled flag.</summary>
    public bool Matches(SourceGrant grant) => grant.IsEnabled && grant.SourceId == SourceId &&
        grant.Generation == GrantGeneration && grant.Formats == Formats;
}

/// <summary>Derived vectors and UTF-16 offsets only, never document text or source root.</summary>
public sealed record EmbeddingCacheEntry(EmbeddingCacheKey Key, IReadOnlyList<EmbeddedSearchHitSegment> Segments)
{
    /// <summary>Obtains a bounded defensive copy. Invalid, non-finite, zero, or incomplete vectors fail closed.</summary>
    public static bool TrySnapshot(EmbeddingCacheKey key, IReadOnlyList<EmbeddedSearchHitSegment> segments,
        out EmbeddingCacheEntry? snapshot)
    {
        snapshot = null;
        if (key is null || !key.IsValid() || segments is null || segments.Count is < 1 or > EmbedDocument.MaximumSegments)
            return false;
        var copy = new List<EmbeddedSearchHitSegment>(segments.Count);
        var previousEnd = 0;
        var vectorCount = 0;
        foreach (var segment in segments)
        {
            if (copy.Count == EmbedDocument.MaximumSegments || segment is null ||
                segment.StartUtf16 != previousEnd || segment.EndUtf16 <= previousEnd ||
                segment.EndUtf16 - segment.StartUtf16 > EmbedDocument.MaximumScalarsPerSegment * 2 ||
                segment.EndUtf16 > EmbedDocument.MaximumSegments * EmbedDocument.MaximumScalarsPerSegment * 2 ||
                segment.Vector is null || (segment.Vector.Count != 0 && segment.Vector.Count != key.Dimensions))
                return false;
            var vector = segment.Vector.Take(key.Dimensions + 1).ToArray();
            if (vector.Length != segment.Vector.Count || vector.Any(x => !float.IsFinite(x)) ||
                vector.Length > 0 && !vector.Any(x => x != 0f))
                return false;
            if (vector.Length > 0) vectorCount++;
            copy.Add(new(segment.StartUtf16, segment.EndUtf16, Array.AsReadOnly(vector)));
            previousEnd = segment.EndUtf16;
        }
        if (copy.Count != segments.Count || vectorCount == 0) return false;
        snapshot = new(key, Array.AsReadOnly(copy.ToArray()));
        return true;
    }
}

/// <summary>Optional role-specific cache bound to the workspace session, not a document authority.</summary>
public interface IWorkspaceEmbeddingCacheStore
{
    /// <summary>Returns only an exact current grant/FTS-bound entry or no candidate.</summary>
    Task<EmbeddingCacheEntry?> ReadEmbeddingAsync(EmbeddingCacheKey key, SourceGrant expected, CancellationToken token);
    /// <summary>Reads the bounded cache snapshot for one exact grant and profile, never a document inventory.
    /// Null means the snapshot could not safely be read; empty means no matching cache entries.</summary>
    Task<IReadOnlyList<EmbeddingCacheEntry>?> ListEmbeddingsAsync(string workspaceId, SourceGrant expected,
        string modelId, string modelRevision, int dimensions, CancellationToken token);
    /// <summary>Publishes a complete entry only while the exact grant and FTS revision permit it.</summary>
    Task<bool> SaveEmbeddingAsync(EmbeddingCacheEntry entry, SourceGrant expected, CancellationToken token);
}

/// <summary>One selected-document cache operation using the live source resolver and existing embedding workflow.</summary>
public sealed class EmbedSelectedSearchHitWithCache(OpenSearchHit opener, ILocalEmbeddingProvider provider)
{
    /// <summary>Uses the exact selected model profile, reopens the source before returning any cached vector.</summary>
    public async Task<EmbeddedSearchHitResult> ExecuteAsync(IWorkspaceSession session, IWorkspaceResources owner,
        SearchHit hit, IReadOnlyCollection<SourceGrant> scope, string modelId, string modelRevision, int dimensions,
        CancellationToken token = default)
    {
        if (!ReferenceEquals(session, owner.Session) || scope is null || hit is null)
            return new(EmbedSelectedSearchHitDisposition.NotAuthorized);
        if (owner is not IWorkspaceRetirementState retirement)
            return new(EmbedSelectedSearchHitDisposition.OwnerUnverified);
        bool OwnerCurrent() => !owner.IsDisposed && !retirement.IsRetired;
        if (!OwnerCurrent()) return new(EmbedSelectedSearchHitDisposition.OwnerRetired);
        if (token.IsCancellationRequested) return new(EmbedSelectedSearchHitDisposition.Cancelled);
        var scoped = scope.ToArray();
        if (scoped.Any(x => x is null) || scoped.GroupBy(x => x.SourceId, StringComparer.Ordinal).Any(x => x.Count() != 1))
            return new(EmbedSelectedSearchHitDisposition.NotAuthorized);
        var opened = await opener.ExecuteAsync(session, session.Id, hit, scoped, token).ConfigureAwait(false);
        if (opened.Disposition != OpenSearchHitDisposition.Opened || opened.Grant is null || opened.OpenedDocumentIdentity is null)
            return new(Map(opened.Disposition));
        var key = new EmbeddingCacheKey(session.Id, hit.SourceId, hit.RelativePath, hit.Revision,
            opened.Grant.Generation, opened.Grant.Formats, modelId, modelRevision, dimensions);
        if (!key.IsValid()) return new(EmbedSelectedSearchHitDisposition.Failed);

        var cache = session as IWorkspaceEmbeddingCacheStore;
        EmbeddingCacheEntry? cached = null;
        try
        {
            if (OwnerCurrent() && cache is not null)
                cached = await cache.ReadEmbeddingAsync(key, opened.Grant, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return new(EmbedSelectedSearchHitDisposition.Cancelled); }
        catch (WorkspaceOwnerRetiredException) { return new(EmbedSelectedSearchHitDisposition.OwnerRetired); }
        catch (WorkspacePersistenceException) { /* A derived cache miss does not replace live validation. */ }
        if (cached is not null && cached.Key == key &&
            EmbeddingCacheEntry.TrySnapshot(key, cached.Segments, out var validated))
        {
            var final = await opener.ExecuteAsync(session, session.Id, hit, scoped, token).ConfigureAwait(false);
            if (!OwnerCurrent()) return new(EmbedSelectedSearchHitDisposition.OwnerRetired);
            if (token.IsCancellationRequested) return new(EmbedSelectedSearchHitDisposition.Cancelled);
            if (final.Disposition != OpenSearchHitDisposition.Opened ||
                final.Grant != opened.Grant || final.OpenedDocumentIdentity != opened.OpenedDocumentIdentity)
                return new(final.Disposition == OpenSearchHitDisposition.Opened ? EmbedSelectedSearchHitDisposition.Stale : Map(final.Disposition));
            // The final segment end must match the actually reopened text, not just a plausible cached range.
            if (final.Document is not null && MatchesDocument(validated!, final.Document.Content))
                return new(EmbedSelectedSearchHitDisposition.Embedded, final.OpenedDocumentIdentity, modelId,
                    modelRevision, dimensions, validated!.Segments);
        }

        var embedded = await new EmbedSelectedSearchHit(opener, provider).ExecuteAsync(session, owner, session.Id,
            hit, scoped, modelId, modelRevision, token).ConfigureAwait(false);
        if (embedded.Disposition != EmbedSelectedSearchHitDisposition.Embedded) return embedded;
        if (embedded.Dimensions == 0) return embedded; // Empty/whitespace documents do not populate the cache.
        if (embedded.Dimensions != dimensions || !EmbeddingCacheEntry.TrySnapshot(key, embedded.Segments, out var entry))
            return new(EmbedSelectedSearchHitDisposition.Failed);
        try
        {
            if (OwnerCurrent() && cache is not null)
                _ = await cache.SaveEmbeddingAsync(entry!, opened.Grant, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return new(EmbedSelectedSearchHitDisposition.Cancelled); }
        catch (WorkspaceOwnerRetiredException) { return new(EmbedSelectedSearchHitDisposition.OwnerRetired); }
        catch (WorkspacePersistenceException) { /* FTS and transient embeddings remain independent. */ }
        if (!OwnerCurrent()) return new(EmbedSelectedSearchHitDisposition.OwnerRetired);
        if (token.IsCancellationRequested) return new(EmbedSelectedSearchHitDisposition.Cancelled);
        var last = await opener.ExecuteAsync(session, session.Id, hit, scoped, token).ConfigureAwait(false);
        if (!OwnerCurrent()) return new(EmbedSelectedSearchHitDisposition.OwnerRetired);
        if (token.IsCancellationRequested) return new(EmbedSelectedSearchHitDisposition.Cancelled);
        return last.Disposition == OpenSearchHitDisposition.Opened && last.Grant == opened.Grant &&
            last.OpenedDocumentIdentity == embedded.Identity
            ? embedded : new(last.Disposition == OpenSearchHitDisposition.Opened
                ? EmbedSelectedSearchHitDisposition.Stale : Map(last.Disposition));
    }

    internal static bool MatchesDocument(EmbeddingCacheEntry entry, string content)
    {
        try
        {
            var slices = EmbedDocument.Segment(content);
            return slices.Count == entry.Segments.Count && slices.Zip(entry.Segments).All(x =>
                x.First.StartUtf16 == x.Second.StartUtf16 && x.First.EndUtf16 == x.Second.EndUtf16 &&
                string.IsNullOrWhiteSpace(x.First.Text) == (x.Second.Vector.Count == 0));
        }
        catch (ArgumentException) { return false; }
    }

    private static EmbedSelectedSearchHitDisposition Map(OpenSearchHitDisposition d) => d switch
    {
        OpenSearchHitDisposition.NotAuthorized => EmbedSelectedSearchHitDisposition.NotAuthorized,
        OpenSearchHitDisposition.Stale => EmbedSelectedSearchHitDisposition.Stale,
        OpenSearchHitDisposition.Cancelled => EmbedSelectedSearchHitDisposition.Cancelled,
        _ => EmbedSelectedSearchHitDisposition.Unavailable
    };
}
