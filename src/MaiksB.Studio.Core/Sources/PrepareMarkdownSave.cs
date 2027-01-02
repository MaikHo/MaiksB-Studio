using System.Security.Cryptography;
using System.Text;
using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.Sources;

/// <summary>Read-only preflight results; none represents a committed save.</summary>
public enum MarkdownSavePreparationDisposition
{
    /// <summary>The unchanged draft matches the observed original. Do not write.</summary>
    Unchanged,
    /// <summary>A bounded exact byte candidate was prepared. Native identity and commit admission remain mandatory.</summary>
    Prepared,
    /// <summary>Explicit intent, owner, or current write grant is absent.</summary>
    NotAuthorized,
    /// <summary>The previously opened byte revision or path no longer matches.</summary>
    Conflict,
    /// <summary>Encoding, size, path or source format cannot be represented losslessly.</summary>
    Unsupported,
    /// <summary>The original could not be checked.</summary>
    Unavailable,
    /// <summary>Cancellation prevented preparation.</summary>
    Cancelled
}

/// <summary>Immutable in-memory byte candidate; not permission to open, create, or replace a file.</summary>
public sealed class PreparedMarkdownSave
{
    private readonly byte[] _bytes;

    internal PreparedMarkdownSave(MarkdownEditSnapshot original, byte[] bytes)
    {
        Original = original;
        _bytes = bytes;
        NewByteRevision = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>The exact previously opened snapshot. Any observed native identities must be checked again by a committing adapter.</summary>
    public MarkdownEditSnapshot Original { get; }
    /// <summary>SHA-256 of the candidate UTF-8 bytes including any preserved encoding BOM.</summary>
    public string NewByteRevision { get; }
    /// <summary>Returns a copy so a consumer cannot accidentally change the checked candidate.</summary>
    public byte[] CopyBytes() => (byte[])_bytes.Clone();
}

/// <summary>Only Prepared returns a candidate; every other outcome leaves the caller's draft untouched.</summary>
public sealed record MarkdownSavePreparationResult(MarkdownSavePreparationDisposition Disposition,
    PreparedMarkdownSave? Candidate = null);

/// <summary>Revalidates the original revision and creates an exact UTF-8 candidate in memory. Never writes to a source.</summary>
public sealed class PrepareMarkdownSave(OpenMarkdownEditSnapshot editOpen)
{
    /// <summary>
    /// A separate explicit human save request is required. Observed identities are not exclusive access or a commit guarantee.
    /// The writer must independently revalidate the identities at publication; preflight alone is not write authority.
    /// </summary>
    public async Task<MarkdownSavePreparationResult> ExecuteAsync(IWorkspaceSourceGrantReader session,
        string workspaceId, MarkdownEditSnapshot original, IReadOnlyList<SourceGrant> scope, string draft,
        bool explicitlyRequested, Func<bool> isCurrent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(isCurrent);

        // Reuse the edit-open authority and bounded read. Do not publish even an in-memory candidate from stale authority.
        var observed = await editOpen.ExecuteAsync(session, workspaceId, original.Identity, original.Grant,
            scope, explicitlyRequested, isCurrent, cancellationToken).ConfigureAwait(false);
        if (observed.Snapshot is not { } current)
            return new(observed.Disposition switch
            {
                MarkdownEditOpenDisposition.NotAuthorized => MarkdownSavePreparationDisposition.NotAuthorized,
                MarkdownEditOpenDisposition.Conflict => MarkdownSavePreparationDisposition.Conflict,
                MarkdownEditOpenDisposition.Unsupported => MarkdownSavePreparationDisposition.Unsupported,
                MarkdownEditOpenDisposition.Cancelled => MarkdownSavePreparationDisposition.Cancelled,
                _ => MarkdownSavePreparationDisposition.Unavailable
            });

        if (!string.Equals(current.ByteRevision, original.ByteRevision, StringComparison.Ordinal) ||
            current.HasUtf8Bom != original.HasUtf8Bom || current.NativeIdentity != original.NativeIdentity)
            return new(MarkdownSavePreparationDisposition.Conflict);

        if (cancellationToken.IsCancellationRequested) return new(MarkdownSavePreparationDisposition.Cancelled);
        if (!isCurrent()) return new(MarkdownSavePreparationDisposition.NotAuthorized);
        if (string.Equals(original.Content, draft, StringComparison.Ordinal))
            return new(MarkdownSavePreparationDisposition.Unchanged);

        var bytes = MarkdownDraftEncoding.TryEncode(draft, original.HasUtf8Bom);
        if (bytes is null) return new(MarkdownSavePreparationDisposition.Unsupported);

        var candidate = new PreparedMarkdownSave(original, bytes);
        if (cancellationToken.IsCancellationRequested) return new(MarkdownSavePreparationDisposition.Cancelled);
        if (!isCurrent()) return new(MarkdownSavePreparationDisposition.NotAuthorized);
        return new(MarkdownSavePreparationDisposition.Prepared, candidate);
    }
}


internal static class MarkdownDraftEncoding
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    internal static byte[]? TryEncode(string draft, bool hasUtf8Bom)
    {
        // A BOM-less source beginning with literal U+FEFF would be reinterpreted on reopen.
        if (!hasUtf8Bom && draft.StartsWith('\uFEFF')) return null;
        try
        {
            var bomLength = hasUtf8Bom ? Bom.Length : 0;
            var count = StrictUtf8.GetByteCount(draft);
            if ((long)count + bomLength > new MarkdownScanLimits().MaxFileBytes) return null;
            var bytes = new byte[count + bomLength];
            if (bomLength != 0) Bom.CopyTo(bytes, 0);
            StrictUtf8.GetBytes(draft.AsSpan(), bytes.AsSpan(bomLength));
            return bytes;
        }
        catch (EncoderFallbackException) { return null; }
    }
}
