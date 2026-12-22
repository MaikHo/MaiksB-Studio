namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>A manually authored plain-text flashcard belonging to one existing lesson.</summary>
public sealed record WorkspaceLearningFlashcard
{
    /// <summary>Maximum UTF-16 code-unit length for each side.</summary>
    public const int MaximumSideLength = 4000;

    /// <summary>Maximum number of flashcards that may belong to one lesson.</summary>
    public const int MaximumPerLesson = 200;

    private WorkspaceLearningFlashcard(string id, string lessonId, string front, string back,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        LessonId = lessonId;
        Front = front;
        Back = back;
        CreatedAtUtc = createdAtUtc;
    }

    /// <summary>Stable independent identifier for this flashcard.</summary>
    public string Id { get; }
    /// <summary>Immutable identifier of the owning lesson.</summary>
    public string LessonId { get; }
    /// <summary>Required manually authored front side.</summary>
    public string Front { get; }
    /// <summary>Required manually authored back side.</summary>
    public string Back { get; }
    /// <summary>UTC instant when the flashcard was created.</summary>
    public DateTimeOffset CreatedAtUtc { get; }

    /// <summary>Creates a flashcard with a fresh identity after strict text validation.</summary>
    public static WorkspaceLearningFlashcard Create(string lessonId, string front, string back)
    {
        if (!IsCanonicalId(lessonId)) throw new ArgumentException("Ungültige Lektion-ID.", nameof(lessonId));
        if (!TryNormalize(front, out var normalizedFront) || !TryNormalize(back, out var normalizedBack))
            throw new ArgumentException("Ungültige Karteikartenseite.");
        return new WorkspaceLearningFlashcard(Guid.NewGuid().ToString("N"), lessonId,
            normalizedFront!, normalizedBack!, DateTimeOffset.UtcNow);
    }

    /// <summary>Validates and reconstructs stored fields without normalizing or replacing data.</summary>
    public static bool TryCreateStored(string id, string lessonId, string front, string back,
        long createdAtUtcTicks, out WorkspaceLearningFlashcard? flashcard)
    {
        flashcard = null;
        if (!IsCanonicalId(id) || !IsCanonicalId(lessonId) || !IsCanonicalStoredText(front) ||
            !IsCanonicalStoredText(back) || createdAtUtcTicks < DateTimeOffset.MinValue.UtcTicks ||
            createdAtUtcTicks > DateTimeOffset.MaxValue.UtcTicks)
            return false;
        flashcard = new WorkspaceLearningFlashcard(id, lessonId, front, back,
            new DateTimeOffset(createdAtUtcTicks, TimeSpan.Zero));
        return true;
    }

    private static bool TryNormalize(string? value, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaximumSideLength || !HasValidUtf16(value)) return false;
        normalized = value.Trim();
        return true;
    }

    private static bool IsCanonicalStoredText(string? value) => !string.IsNullOrWhiteSpace(value) &&
        value.Length <= MaximumSideLength && string.Equals(value, value.Trim(), StringComparison.Ordinal) &&
        HasValidUtf16(value);

    private static bool HasValidUtf16(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            if (char.IsHighSurrogate(value[index]))
            {
                if (index + 1 >= value.Length || !char.IsLowSurrogate(value[index + 1])) return false;
                index++;
            }
            else if (char.IsLowSurrogate(value[index])) return false;
        }
        return true;
    }

    private static bool IsCanonicalId(string? value) => value is not null &&
        Guid.TryParseExact(value, "N", out var parsed) &&
        string.Equals(parsed.ToString("N"), value, StringComparison.Ordinal);

    internal static bool IsCanonicalIdentity(string? value) => IsCanonicalId(value);

    /// <summary>Returns this card with validated editable sides while retaining identity, owner and creation time.</summary>
    public WorkspaceLearningFlashcard WithEditableText(string front, string back)
    {
        if (!TryNormalize(front, out var normalizedFront) || !TryNormalize(back, out var normalizedBack))
            throw new ArgumentException("Ungültige Karteikartenseite.");
        return new WorkspaceLearningFlashcard(Id, LessonId, normalizedFront!, normalizedBack!, CreatedAtUtc);
    }
}
