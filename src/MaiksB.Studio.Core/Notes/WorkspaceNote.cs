using MaiksB.Studio.Core.Bookmarks;

namespace MaiksB.Studio.Core.Notes;

/// <summary>An authoritative text note stored independently from source documents and the search index.</summary>
public sealed record WorkspaceNote
{
    /// <summary>Maximum content length accepted for one note.</summary>
    public const int MaximumContentLength = 1_000_000;

    private WorkspaceNote(string id, string content, DateTimeOffset createdAtUtc, DateTimeOffset updatedAtUtc,
        long revision, BookmarkReference? sourceReference = null)
    {
        Id = id;
        Content = content;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        Revision = revision;
        SourceReference = sourceReference;
    }

    /// <summary>Stable, independently generated identifier for this note.</summary>
    public string Id { get; }

    /// <summary>User-authored text; it contains no implicit source binding.</summary>
    public string Content { get; }

    /// <summary>UTC instant when this note was created.</summary>
    public DateTimeOffset CreatedAtUtc { get; }

    /// <summary>UTC instant when this note was last edited.</summary>
    public DateTimeOffset UpdatedAtUtc { get; }

    /// <summary>Monotonic per-note revision used as the write precondition; independent of wall-clock time.</summary>
    public long Revision { get; }

    /// <summary>Optional explicitly captured source identity; never grants authority to reopen it.</summary>
    public BookmarkReference? SourceReference { get; }

    /// <summary>Creates a new note with a fresh independent identifier.</summary>
    public static WorkspaceNote Create(string content)
    {
        ValidateContent(content);
        var now = DateTimeOffset.UtcNow;
        return new WorkspaceNote(Guid.NewGuid().ToString("N"), content, now, now, 0);
    }

    /// <summary>Returns this note with changed text while retaining its identifier and creation instant.</summary>
    public WorkspaceNote WithContent(string content)
    {
        ValidateContent(content);
        var now = DateTimeOffset.UtcNow;
        if (now < CreatedAtUtc) now = CreatedAtUtc;
        return new WorkspaceNote(Id, content, CreatedAtUtc, now, checked(Revision + 1), SourceReference);
    }

    /// <summary>Returns this note with an explicit optional source reference and the next CAS revision.</summary>
    public WorkspaceNote WithSourceReference(BookmarkReference? reference)
    {
        var now = DateTimeOffset.UtcNow;
        if (now < CreatedAtUtc) now = CreatedAtUtc;
        return new WorkspaceNote(Id, Content, CreatedAtUtc, now, checked(Revision + 1), reference);
    }

    /// <summary>Validates and reconstructs a row read from the authoritative database.</summary>
    public static bool TryCreateStored(string id, string content, long createdAtUtcTicks,
        long updatedAtUtcTicks, long revision, out WorkspaceNote? note, BookmarkReference? sourceReference = null)
    {
        note = null;
        if (!Guid.TryParseExact(id, "N", out var parsedId) ||
            !string.Equals(parsedId.ToString("N"), id, StringComparison.Ordinal) ||
            content is null || content.Length > MaximumContentLength ||
            createdAtUtcTicks < DateTimeOffset.MinValue.UtcTicks ||
            createdAtUtcTicks > DateTimeOffset.MaxValue.UtcTicks ||
            updatedAtUtcTicks < createdAtUtcTicks || updatedAtUtcTicks > DateTimeOffset.MaxValue.UtcTicks || revision < 0)
            return false;

        if (sourceReference is not null && !BookmarkReference.TryCreate(sourceReference.WorkspaceId,
                sourceReference.SourceId, sourceReference.RelativePath, sourceReference.Revision, out _)) return false;
        note = new WorkspaceNote(id, content,
            new DateTimeOffset(createdAtUtcTicks, TimeSpan.Zero),
            new DateTimeOffset(updatedAtUtcTicks, TimeSpan.Zero), revision, sourceReference);
        return true;
    }

    private static void ValidateContent(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaximumContentLength)
            throw new ArgumentException("Der Notiztext ist zu lang.", nameof(content));
    }
}
