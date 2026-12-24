namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>A manually authored lesson belonging to one learning path.</summary>
public sealed record WorkspaceLearningLesson
{
    /// <summary>Maximum length of a displayed lesson title.</summary>
    public const int MaximumTitleLength = 120;

    /// <summary>Maximum length of optional manually authored lesson text.</summary>
    public const int MaximumTextLength = 4000;

    private WorkspaceLearningLesson(string id, string pathId, string title, string? text, bool isCompleted,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        PathId = pathId;
        Title = title;
        Text = text;
        IsCompleted = isCompleted;
        CreatedAtUtc = createdAtUtc;
    }

    /// <summary>Stable independent identifier for this lesson.</summary>
    public string Id { get; }

    /// <summary>Identifier of the existing learning path that owns this lesson.</summary>
    public string PathId { get; }

    /// <summary>User-authored title.</summary>
    public string Title { get; }

    /// <summary>Optional user-authored text.</summary>
    public string? Text { get; }

    /// <summary>Whether the user explicitly marked this lesson complete.</summary>
    public bool IsCompleted { get; }

    /// <summary>UTC instant when the lesson was created.</summary>
    public DateTimeOffset CreatedAtUtc { get; }

    /// <summary>Creates the same lesson identity with a validated replacement title.</summary>
    public WorkspaceLearningLesson WithTitle(string title)
    {
        ValidateContent(title, Text);
        return new WorkspaceLearningLesson(Id, PathId, title.Trim(), Text, IsCompleted, CreatedAtUtc);
    }

    /// <summary>Creates the same lesson identity with validated replacement text.</summary>
    public WorkspaceLearningLesson WithText(string? text)
    {
        ValidateContent(Title, text);
        return new WorkspaceLearningLesson(Id, PathId, Title, NormalizeText(text), IsCompleted, CreatedAtUtc);
    }

    /// <summary>Creates the same lesson identity with an explicit completion state.</summary>
    public WorkspaceLearningLesson WithCompletion(bool isCompleted) =>
        new(Id, PathId, Title, Text, isCompleted, CreatedAtUtc);

    /// <summary>Creates a lesson with a fresh identifier after validating its values.</summary>
    public static WorkspaceLearningLesson Create(string pathId, string title, string? text = null)
    {
        ValidatePathId(pathId);
        ValidateContent(title, text);
        return new WorkspaceLearningLesson(Guid.NewGuid().ToString("N"), pathId, title.Trim(),
            NormalizeText(text), false, DateTimeOffset.UtcNow);
    }

    /// <summary>Validates and reconstructs a persisted lesson.</summary>
    public static bool TryCreateStored(string id, string pathId, string title, string? text,
        long createdAtUtcTicks, out WorkspaceLearningLesson? lesson, bool isCompleted = false)
    {
        lesson = null;
        if (!IsCanonicalId(id) || !IsCanonicalId(pathId) ||
            string.IsNullOrWhiteSpace(title) || title.Length > MaximumTitleLength ||
            !string.Equals(title, title.Trim(), StringComparison.Ordinal) || !HasValidUtf16(title) ||
            text is { Length: > MaximumTextLength } ||
            text is not null && (!string.Equals(text, NormalizeText(text), StringComparison.Ordinal) || !HasValidUtf16(text)) ||
            createdAtUtcTicks < DateTimeOffset.MinValue.UtcTicks ||
            createdAtUtcTicks > DateTimeOffset.MaxValue.UtcTicks)
            return false;

        lesson = new WorkspaceLearningLesson(id, pathId, title, text, isCompleted,
            new DateTimeOffset(createdAtUtcTicks, TimeSpan.Zero));
        return true;
    }

    private static void ValidatePathId(string pathId)
    {
        ArgumentNullException.ThrowIfNull(pathId);
        if (!IsCanonicalId(pathId)) throw new ArgumentException("Ungültige Lernpfad-ID.", nameof(pathId));
    }

    private static void ValidateContent(string title, string? text)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > MaximumTitleLength)
            throw new ArgumentException("Der Lektionstitel muss zwischen 1 und 120 Zeichen enthalten.", nameof(title));
        if (!HasValidUtf16(title))
            throw new ArgumentException("Der Lektionstitel enthält ungültige Unicode-Zeichen.", nameof(title));
        if (text is { Length: > MaximumTextLength })
            throw new ArgumentException("Der Lektionstext darf höchstens 4000 Zeichen enthalten.", nameof(text));
        if (text is not null && !HasValidUtf16(text))
            throw new ArgumentException("Der Lektionstext enthält ungültige Unicode-Zeichen.", nameof(text));
    }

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

    private static string? NormalizeText(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static bool IsCanonicalId(string value) => Guid.TryParseExact(value, "N", out var parsed) &&
        string.Equals(parsed.ToString("N"), value, StringComparison.Ordinal);
}
