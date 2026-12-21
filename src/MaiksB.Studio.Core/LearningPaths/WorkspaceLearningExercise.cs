namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>A manually authored plain-text exercise belonging to one existing lesson.</summary>
public sealed record WorkspaceLearningExercise
{
    /// <summary>Maximum length of the required exercise prompt and optional hint.</summary>
    public const int MaximumTextLength = 4000;

    /// <summary>Maximum number of exercises that may belong to one lesson.</summary>
    public const int MaximumPerLesson = 200;

    private WorkspaceLearningExercise(string id, string lessonId, string prompt, string? solutionHint,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        LessonId = lessonId;
        Prompt = prompt;
        SolutionHint = solutionHint;
        CreatedAtUtc = createdAtUtc;
    }

    /// <summary>Stable independent identifier for this exercise.</summary>
    public string Id { get; }

    /// <summary>Immutable identifier of the owning lesson.</summary>
    public string LessonId { get; }

    /// <summary>Required user-authored plain-text task.</summary>
    public string Prompt { get; }

    /// <summary>Optional user-authored plain-text solution hint.</summary>
    public string? SolutionHint { get; }

    /// <summary>UTC instant when the exercise was created.</summary>
    public DateTimeOffset CreatedAtUtc { get; }

    /// <summary>Creates a new exercise with a fresh identity after validating its text.</summary>
    public static WorkspaceLearningExercise Create(string lessonId, string prompt, string? solutionHint = null)
    {
        ValidateLessonId(lessonId);
        ValidateText(prompt, nameof(prompt), required: true);
        ValidateText(solutionHint, nameof(solutionHint), required: false);
        _ = TryNormalizeEditableText(prompt, solutionHint, out var normalizedPrompt, out var normalizedHint);
        return new WorkspaceLearningExercise(Guid.NewGuid().ToString("N"), lessonId, normalizedPrompt!,
            normalizedHint, DateTimeOffset.UtcNow);
    }

    /// <summary>Validates and normalizes editable exercise text using the same bounds as exercise creation.</summary>
    public static bool TryNormalizeEditableText(string? prompt, string? solutionHint, out string? normalizedPrompt,
        out string? normalizedHint)
    {
        normalizedPrompt = null;
        normalizedHint = null;
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > MaximumTextLength ||
            solutionHint is { Length: > MaximumTextLength }) return false;
        normalizedPrompt = prompt.Trim();
        normalizedHint = NormalizeOptional(solutionHint);
        return true;
    }

    /// <summary>Validates and normalizes edit text while rejecting unpaired UTF-16 surrogates.</summary>
    public static bool TryNormalizeEditText(string? prompt, string? solutionHint, out string? normalizedPrompt,
        out string? normalizedHint)
    {
        if (!TryNormalizeEditableText(prompt, solutionHint, out normalizedPrompt, out normalizedHint) ||
            !HasValidUtf16(prompt!) || solutionHint is not null && !HasValidUtf16(solutionHint))
        {
            normalizedPrompt = null;
            normalizedHint = null;
            return false;
        }
        return true;
    }

    /// <summary>Reports whether a value has the canonical lowercase compact GUID form used by stored identities.</summary>
    internal static bool IsCanonicalIdentity(string? value) => IsCanonicalId(value);

    /// <summary>Returns this exercise with validated editable text while retaining its identity, owner and creation time.</summary>
    public WorkspaceLearningExercise WithEditableText(string prompt, string? solutionHint)
    {
        if (!TryNormalizeEditText(prompt, solutionHint, out var normalizedPrompt, out var normalizedHint))
            throw new ArgumentException("Ungültiger Übungstext.");
        return new WorkspaceLearningExercise(Id, LessonId, normalizedPrompt!, normalizedHint, CreatedAtUtc);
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

    /// <summary>Validates and reconstructs a persisted exercise without changing its values.</summary>
    public static bool TryCreateStored(string id, string lessonId, string prompt, string? solutionHint,
        long createdAtUtcTicks, out WorkspaceLearningExercise? exercise)
    {
        exercise = null;
        if (!IsCanonicalId(id) || !IsCanonicalId(lessonId) || string.IsNullOrWhiteSpace(prompt) ||
            prompt.Length > MaximumTextLength || !string.Equals(prompt, prompt.Trim(), StringComparison.Ordinal) ||
            solutionHint is { Length: > MaximumTextLength } ||
            solutionHint is not null && (string.IsNullOrWhiteSpace(solutionHint) ||
                !string.Equals(solutionHint, solutionHint.Trim(), StringComparison.Ordinal)) ||
            createdAtUtcTicks < DateTimeOffset.MinValue.UtcTicks ||
            createdAtUtcTicks > DateTimeOffset.MaxValue.UtcTicks)
            return false;

        exercise = new WorkspaceLearningExercise(id, lessonId, prompt, solutionHint,
            new DateTimeOffset(createdAtUtcTicks, TimeSpan.Zero));
        return true;
    }

    private static void ValidateLessonId(string lessonId)
    {
        ArgumentNullException.ThrowIfNull(lessonId);
        if (!IsCanonicalId(lessonId)) throw new ArgumentException("Ungültige Lektion-ID.", nameof(lessonId));
    }

    private static void ValidateText(string? value, string parameter, bool required)
    {
        if (required && string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Die Aufgabenstellung darf nicht leer sein.", parameter);
        if (value is { Length: > MaximumTextLength })
            throw new ArgumentException("Der Übungstext darf höchstens 4000 Zeichen enthalten.", parameter);
    }

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsCanonicalId(string? value) => value is not null &&
        Guid.TryParseExact(value, "N", out var parsed) &&
        string.Equals(parsed.ToString("N"), value, StringComparison.Ordinal);
}
