using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Search;

/// <summary>An explicitly selected transient query vector and its model provenance.</summary>
/// <remarks>The vector and labels are caller supplied; they do not attest a provider or authorize a workspace.</remarks>
public sealed record SemanticQueryVectorProfile(string WorkspaceId, string ModelId, string ModelRevision,
    int Dimensions, IReadOnlyList<float> Vector);

/// <summary>A currently revalidated document ranked by its best matching segment cosine.</summary>
public sealed record TransientSemanticDocumentRank(OpenedSourceDocumentIdentity Identity, double CosineSimilarity);

/// <summary>Safe terminal categories for one transient semantic ranking attempt.</summary>
public enum TransientSemanticRankingDisposition
{
    /// <summary>The bounded input was evaluated; an empty list is a valid result.</summary>
    Ranked,
    /// <summary>The caller cancelled; no partial ranking is exposed.</summary>
    Cancelled,
    /// <summary>The workspace/session or supplied source scope did not match.</summary>
    NotAuthorized,
    /// <summary>The workspace owner was retired or did not provide explicit retirement evidence.</summary>
    OwnerUnavailable,
    /// <summary>More candidate entries were supplied than the operation accepts.</summary>
    InputLimitExceeded
}

/// <summary>Atomic outcome of ranking a bounded snapshot of transient embedded search-hit results.</summary>
public sealed record TransientSemanticRankingResult(TransientSemanticRankingDisposition Disposition,
    int RejectedCandidateCount, IReadOnlyList<TransientSemanticDocumentRank> Hits)
{
    /// <summary>Whether the complete ranking was discarded due to cancellation.</summary>
    public bool IsCancelled => Disposition == TransientSemanticRankingDisposition.Cancelled;
    /// <summary>Whether candidate input exceeded the bounded operation limit.</summary>
    public bool InputLimitExceeded => Disposition == TransientSemanticRankingDisposition.InputLimitExceeded;
}

/// <summary>
/// Ranks up to 100 already embedded documents against one explicitly selected query vector, after revalidating
/// every candidate through the current workspace grant and complete source scan.
/// </summary>
/// <remarks>
/// This computes cosine similarity only; it makes no provider call and reads no vector store. A successful result
/// says only that each returned transient candidate passed a current grant and revision check. Checks across
/// candidates are not one transaction and can race a later revoke. This does not establish index completeness,
/// recall, or model quality. Eligible duplicate identities count once at the first eligible, currently revalidated
/// input position. An optional minimum cosine is supplied by the caller and must be calibrated for the explicitly
/// selected model revision; this ranker provides no default or calibration.
/// </remarks>
public sealed class RankTransientSemanticDocuments(OpenSearchHit openSearchHit)
{
    /// <summary>Maximum number of candidate results captured from one call.</summary>
    public const int MaximumCandidates = 100;

    /// <summary>Returns deterministic cosine-ranked documents from a bounded one-time input snapshot.</summary>
    /// <param name="session">The live session used by <see cref="OpenSearchHit"/> to read current grants.</param>
    /// <param name="owner">The exact live workspace owner paired with the session.</param>
    /// <param name="query">The explicitly selected query vector and model provenance.</param>
    /// <param name="candidates">Transient results previously produced by <see cref="EmbedSelectedSearchHit"/>.</param>
    /// <param name="authorizedSourceScope">The host's explicit source scope; current grants are rechecked per candidate.</param>
    /// <param name="limit">Maximum returned results from 1 through 100.</param>
    /// <param name="minimumCosineSimilarity">Optional inclusive cosine cutoff in [-1, 1], calibrated by the caller for this exact model revision.</param>
    /// <param name="cancellationToken">Cancellation discards the complete result.</param>
    public async Task<TransientSemanticRankingResult> ExecuteAsync(IWorkspaceSession session, IWorkspaceResources owner,
        SemanticQueryVectorProfile query, IReadOnlyList<EmbeddedSearchHitResult> candidates,
        IReadOnlyCollection<SourceGrant> authorizedSourceScope, int limit,
        CancellationToken cancellationToken = default, double? minimumCosineSimilarity = null)
    {
        ArgumentNullException.ThrowIfNull(openSearchHit);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(authorizedSourceScope);
        if (limit is < 1 or > MaximumCandidates) throw new ArgumentOutOfRangeException(nameof(limit));
        if (minimumCosineSimilarity is { } minimum && (!double.IsFinite(minimum) || minimum is < -1d or > 1d))
            throw new ArgumentOutOfRangeException(nameof(minimumCosineSimilarity),
                "The optional cosine cutoff must be finite and within [-1, 1].");

        var ownerState = CheckOwner(session, owner);
        if (ownerState != OwnerState.Valid) return Empty(ownerState, 0);
        if (!string.Equals(session.Id, query.WorkspaceId, StringComparison.Ordinal) ||
            !string.Equals(owner.Session.Id, session.Id, StringComparison.Ordinal))
            return Empty(OwnerState.InvalidScope, 0);

        if (!WorkspaceId.TryParse(query.WorkspaceId, out _))
            throw new ArgumentException("A canonical workspace identity is required.", nameof(query));
        if (string.IsNullOrWhiteSpace(query.ModelId) || string.IsNullOrWhiteSpace(query.ModelRevision) ||
            query.Dimensions is < 1 or > 4096 ||
            !TrySnapshotVector(query.Vector, query.Dimensions, allowEmpty: false, out var queryVector) ||
            !HasFiniteNonZeroNorm(queryVector))
            throw new ArgumentException("The selected query profile must have a finite, non-zero vector matching its explicit dimensions.", nameof(query));

        if (cancellationToken.IsCancellationRequested) return Cancelled();

        // Existing source-grant contracts define no collection-size limit. Capture this host scope once without
        // inventing a new grant-count policy; candidate vectors and provider-defined segments remain bounded.
        var scopeSnapshot = authorizedSourceScope.ToArray();
        if (scopeSnapshot.Any(grant => grant is null) ||
            scopeSnapshot.GroupBy(grant => grant.SourceId, StringComparer.Ordinal).Any(group => group.Count() > 1))
            return Empty(OwnerState.InvalidScope, 0);
        var candidatesSnapshot = new List<CandidateSnapshot>();
        using (var enumerator = candidates.GetEnumerator())
        {
            while (candidatesSnapshot.Count <= MaximumCandidates && enumerator.MoveNext())
            {
                if (cancellationToken.IsCancellationRequested) return Cancelled();
                if (candidatesSnapshot.Count == MaximumCandidates)
                    return new(TransientSemanticRankingDisposition.InputLimitExceeded, 0,
                        Array.Empty<TransientSemanticDocumentRank>());
                candidatesSnapshot.Add(Snapshot(enumerator.Current));
            }
        }

        var seenValidIdentities = new HashSet<SearchDocumentKey>();
        var rejected = 0;
        var ranked = new List<TransientSemanticDocumentRank>();
        foreach (var candidate in candidatesSnapshot)
        {
            if (cancellationToken.IsCancellationRequested) return Cancelled();
            if (!candidate.IsValid || candidate.Identity is null ||
                !string.Equals(candidate.WorkspaceId, query.WorkspaceId, StringComparison.Ordinal) ||
                !string.Equals(candidate.ModelId, query.ModelId, StringComparison.Ordinal) ||
                !string.Equals(candidate.ModelRevision, query.ModelRevision, StringComparison.Ordinal) ||
                candidate.Dimensions != query.Dimensions ||
                !string.Equals(candidate.Identity.WorkspaceId, query.WorkspaceId, StringComparison.Ordinal))
            {
                rejected++;
                continue;
            }

            var identityKey = KeyOf(candidate.Identity);
            if (seenValidIdentities.Contains(identityKey))
            {
                rejected++;
                continue;
            }

            var hit = new SearchHit(candidate.Identity.WorkspaceId, candidate.Identity.SourceId,
                candidate.Identity.RelativePath, candidate.Identity.Revision, string.Empty);
            var opened = await openSearchHit.ExecuteAsync(session, query.WorkspaceId, hit, scopeSnapshot,
                cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested || opened.Disposition == OpenSearchHitDisposition.Cancelled)
                return Cancelled();
            var ownerAfterCheck = CheckOwner(session, owner);
            if (ownerAfterCheck != OwnerState.Valid) return Empty(ownerAfterCheck, rejected);
            if (opened.Disposition != OpenSearchHitDisposition.Opened || opened.OpenedDocumentIdentity is null ||
                !SameIdentity(candidate.Identity, opened.OpenedDocumentIdentity))
            {
                rejected++;
                continue;
            }

            var best = double.NegativeInfinity;
            foreach (var segment in candidate.Segments!)
            {
                if (cancellationToken.IsCancellationRequested) return Cancelled();
                var similarity = Cosine(queryVector, segment!);
                if (similarity > best) best = similarity;
            }
            if (!double.IsFinite(best) || best < -1d || best > 1d)
            {
                rejected++;
                continue;
            }
            if (minimumCosineSimilarity is { } cutoff && best < cutoff)
            {
                rejected++;
                continue;
            }
            seenValidIdentities.Add(identityKey);
            ranked.Add(new(opened.OpenedDocumentIdentity, best));
        }

        if (cancellationToken.IsCancellationRequested) return Cancelled();
        var finalOwner = CheckOwner(session, owner);
        if (finalOwner != OwnerState.Valid) return Empty(finalOwner, rejected);
        var result = ranked.OrderByDescending(item => item.CosineSimilarity)
            .ThenBy(item => item.Identity.WorkspaceId, StringComparer.Ordinal)
            .ThenBy(item => item.Identity.SourceId, StringComparer.Ordinal)
            .ThenBy(item => item.Identity.RelativePath, StringComparer.Ordinal)
            .ThenBy(item => item.Identity.Revision, StringComparer.Ordinal)
            .Take(limit).ToArray();
        return cancellationToken.IsCancellationRequested
            ? Cancelled()
            : new(TransientSemanticRankingDisposition.Ranked, rejected, Array.AsReadOnly(result));
    }

    private static CandidateSnapshot Snapshot(EmbeddedSearchHitResult? result)
    {
        if (result is null || result.Disposition != EmbedSelectedSearchHitDisposition.Embedded || result.Identity is null ||
            result.Segments is null)
            return CandidateSnapshot.Invalid;
        if (result.Dimensions is < 1 or > 4096) return CandidateSnapshot.Invalid;
        var segments = new List<float[]>();
        using var enumerator = result.Segments.GetEnumerator();
        for (var count = 0; count <= EmbedDocument.MaximumSegments; count++)
        {
            if (!enumerator.MoveNext()) break;
            if (count == EmbedDocument.MaximumSegments) return CandidateSnapshot.Invalid;
            var segment = enumerator.Current;
            if (segment?.Vector is null ||
                !TrySnapshotVector(segment.Vector, result.Dimensions, allowEmpty: true, out var vector))
                return CandidateSnapshot.Invalid;
            if (vector.Length == 0) continue;
            if (!HasFiniteNonZeroNorm(vector)) return CandidateSnapshot.Invalid;
            segments.Add(vector);
        }

        if (segments.Count == 0) return CandidateSnapshot.Invalid;
        return new(true, result.Identity, result.Identity.WorkspaceId, result.ModelId, result.ModelRevision,
            result.Dimensions, Array.AsReadOnly(segments.ToArray()));
    }

    private static bool TrySnapshotVector(IReadOnlyList<float>? vector, int dimensions, bool allowEmpty,
        out float[] snapshot)
    {
        snapshot = Array.Empty<float>();
        if (vector is null || dimensions is < 1 or > 4096) return false;

        var values = new float[dimensions];
        using var enumerator = vector.GetEnumerator();
        if (!enumerator.MoveNext()) return allowEmpty;
        values[0] = enumerator.Current;
        for (var index = 1; index < dimensions; index++)
        {
            if (!enumerator.MoveNext()) return false;
            values[index] = enumerator.Current;
        }
        if (enumerator.MoveNext()) return false;
        snapshot = values;
        return true;
    }

    private static bool HasFiniteNonZeroNorm(IReadOnlyList<float> vector)
    {
        var squared = 0d;
        foreach (var value in vector)
        {
            if (!float.IsFinite(value)) return false;
            squared += (double)value * value;
        }
        return double.IsFinite(squared) && squared > 0d;
    }

    private static double Cosine(IReadOnlyList<float> left, IReadOnlyList<float> right)
    {
        var dot = 0d;
        var leftNorm = 0d;
        var rightNorm = 0d;
        for (var index = 0; index < left.Count; index++)
        {
            var a = (double)left[index];
            var b = (double)right[index];
            if (!double.IsFinite(a) || !double.IsFinite(b)) return double.NaN;
            dot += a * b;
            leftNorm += a * a;
            rightNorm += b * b;
        }
        if (leftNorm <= 0d || rightNorm <= 0d || !double.IsFinite(leftNorm) || !double.IsFinite(rightNorm))
            return double.NaN;
        return Math.Clamp(dot / (Math.Sqrt(leftNorm) * Math.Sqrt(rightNorm)), -1d, 1d);
    }

    private static SearchDocumentKey KeyOf(OpenedSourceDocumentIdentity identity) =>
        new(identity.WorkspaceId, identity.SourceId, identity.RelativePath, identity.Revision);

    private static bool SameIdentity(OpenedSourceDocumentIdentity left, OpenedSourceDocumentIdentity right) =>
        left == right;

    private static OwnerState CheckOwner(IWorkspaceSession session, IWorkspaceResources owner)
    {
        if (!ReferenceEquals(session, owner.Session)) return OwnerState.InvalidScope;
        if (owner is not IWorkspaceRetirementState retirement) return OwnerState.Unverified;
        return retirement.IsRetired || owner.IsDisposed ? OwnerState.Retired : OwnerState.Valid;
    }

    private static TransientSemanticRankingResult Empty(OwnerState state, int rejected) =>
        new(state == OwnerState.InvalidScope
                ? TransientSemanticRankingDisposition.NotAuthorized
                : TransientSemanticRankingDisposition.OwnerUnavailable,
            rejected, Array.Empty<TransientSemanticDocumentRank>());
    private static TransientSemanticRankingResult Cancelled() =>
        new(TransientSemanticRankingDisposition.Cancelled, 0, Array.Empty<TransientSemanticDocumentRank>());

    private enum OwnerState { Valid, InvalidScope, Retired, Unverified }

    private sealed record CandidateSnapshot(bool IsValid, OpenedSourceDocumentIdentity? Identity, string? WorkspaceId,
        string? ModelId, string? ModelRevision, int Dimensions, IReadOnlyList<float[]>? Segments)
    {
        public static CandidateSnapshot Invalid { get; } = new(false, null, null, null, null, 0, null);
    }

}
