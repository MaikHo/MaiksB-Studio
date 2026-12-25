using MaiksB.Studio.Core.Workspaces;

namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>Identifies one kind of manually authored learning item.</summary>
public enum LearningSourceOwnerKind
{
    /// <summary>A learning path.</summary>
    Path,
    /// <summary>A lesson belonging to a path.</summary>
    Lesson,
    /// <summary>An exercise belonging to a lesson.</summary>
    Exercise,
    /// <summary>A flashcard belonging to a lesson.</summary>
    Flashcard
}

/// <summary>Stable selection identity with its complete parent chain; no source access authority.</summary>
public sealed record LearningSourceOwner
{
    private LearningSourceOwner(LearningSourceOwnerKind kind, string pathId, string? lessonId, string itemId)
    {
        Kind = kind; PathId = pathId; LessonId = lessonId; ItemId = itemId;
    }

    /// <summary>Selected item kind.</summary>
    public LearningSourceOwnerKind Kind { get; }
    /// <summary>Owning learning path.</summary>
    public string PathId { get; }
    /// <summary>Owning lesson, null only for a path.</summary>
    public string? LessonId { get; }
    /// <summary>Stable selected item identity.</summary>
    public string ItemId { get; }

    /// <summary>Creates a canonical, structurally consistent selection identity.</summary>
    public static bool TryCreate(LearningSourceOwnerKind kind, string? pathId, string? lessonId,
        string? itemId, out LearningSourceOwner? owner)
    {
        owner = null;
        if (!IsId(pathId) || !IsId(itemId) || !Enum.IsDefined(kind)) return false;
        if (kind == LearningSourceOwnerKind.Path ? lessonId is not null || itemId != pathId :
            !IsId(lessonId) || kind == LearningSourceOwnerKind.Lesson && itemId != lessonId) return false;
        owner = new(kind, pathId!, lessonId, itemId!);
        return true;
    }

    private static bool IsId(string? value) => Guid.TryParseExact(value, "N", out var id) &&
        string.Equals(id.ToString("N"), value, StringComparison.Ordinal);
}

/// <summary>Ordered, manually authored citations (for example title, URL or page) without dereferencing rights.</summary>
public sealed class WorkspaceLearningSourceReferences
{
    /// <summary>Maximum references per learning item.</summary>
    public const int MaximumCount = 20;
    /// <summary>Maximum UTF-16 code units per reference.</summary>
    public const int MaximumReferenceLength = 1024;
    /// <summary>Maximum total UTF-16 code units across references.</summary>
    public const int MaximumTotalLength = 8192;

    private WorkspaceLearningSourceReferences(string workspaceId, LearningSourceOwner owner, string[] references)
    {
        WorkspaceId = workspaceId; Owner = owner; References = Array.AsReadOnly(references);
    }

    /// <summary>Explicit workspace binding of the in-memory snapshot.</summary>
    public string WorkspaceId { get; }
    /// <summary>Selected learning item and parent chain.</summary>
    public LearningSourceOwner Owner { get; }
    /// <summary>Ordered literal strings, not executable paths or permissions.</summary>
    public IReadOnlyList<string> References { get; }

    /// <summary>Validates and defensively snapshots the supplied references, without normalization.</summary>
    public static bool TryCreate(string? workspaceId, LearningSourceOwner? owner, IEnumerable<string>? references,
        out WorkspaceLearningSourceReferences? result)
    {
        result = null;
        if (!MaiksB.Studio.Core.Workspaces.WorkspaceId.TryParse(workspaceId, out _) || owner is null || references is null)
            return false;
        var copy = new List<string>();
        var total = 0;
        foreach (var reference in references)
        {
            if (copy.Count == MaximumCount || string.IsNullOrWhiteSpace(reference) ||
                reference.Length > MaximumReferenceLength || !string.Equals(reference, reference.Trim(), StringComparison.Ordinal) ||
                !ValidText(reference) || (total += reference.Length) > MaximumTotalLength) return false;
            copy.Add(reference);
        }
        result = new(workspaceId!, owner, copy.ToArray());
        return true;
    }

    /// <summary>Checks an exact expected snapshot rather than treating another workspace as interchangeable.</summary>
    public bool Matches(WorkspaceLearningSourceReferences other) => WorkspaceId == other.WorkspaceId &&
        Owner == other.Owner && References.SequenceEqual(other.References, StringComparer.Ordinal);

    private static bool ValidText(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            var c = value[index];
            if (char.IsControl(c) || char.IsLowSurrogate(c)) return false;
            if (char.IsHighSurrogate(c) && (++index >= value.Length || !char.IsLowSurrogate(value[index]))) return false;
        }
        return true;
    }
}

/// <summary>Workspace-scoped read and compare-and-swap write of literal citations.</summary>
public interface IWorkspaceLearningSourceReferenceStore
{
    /// <summary>Identity of this capability.</summary>
    string WorkspaceId { get; }
    /// <summary>Returns the current snapshot, including an empty list for an existing item without citations.</summary>
    Task<LearningSourceReferenceResult> ReadAsync(LearningSourceOwner owner, CancellationToken cancellationToken = default);
    /// <summary>Updates only the same item if the previously read snapshot still matches.</summary>
    Task<LearningSourceReferenceResult> SaveAsync(WorkspaceLearningSourceReferences expected,
        WorkspaceLearningSourceReferences replacement, CancellationToken cancellationToken = default);
}

/// <summary>Result of a citation operation.</summary>
public sealed record LearningSourceReferenceResult(LearningSourceReferenceStatus Status,
    WorkspaceLearningSourceReferences? Snapshot);

/// <summary>Explicit result states.</summary>
public enum LearningSourceReferenceStatus
{
    /// <summary>The read or explicit write completed.</summary>
    Completed,
    /// <summary>The selected identity differs from the bound workspace.</summary>
    WorkspaceMismatch,
    /// <summary>The input was not a valid reference snapshot.</summary>
    Invalid,
    /// <summary>The selected item or parent relationship does not exist.</summary>
    NotFound,
    /// <summary>The previously read snapshot no longer matches.</summary>
    Conflict
}

/// <summary>Validates workspace-bound manual learning citations before invoking the authoritative store.</summary>
public sealed class LearningSourceReferenceOperations
{
    /// <summary>Reads citations for the selected item without opening any referenced document.</summary>
    public Task<LearningSourceReferenceResult> ReadAsync(WorkspaceId workspace, IWorkspaceLearningSourceReferenceStore store,
        LearningSourceOwner owner, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(owner);
        token.ThrowIfCancellationRequested();
        return Matches(workspace, store) ? store.ReadAsync(owner, token) : Result(LearningSourceReferenceStatus.WorkspaceMismatch);
    }

    /// <summary>Persists manually supplied lines after validating the exact expected item snapshot.</summary>
    public Task<LearningSourceReferenceResult> SaveAsync(WorkspaceId workspace, IWorkspaceLearningSourceReferenceStore store,
        WorkspaceLearningSourceReferences expected, IEnumerable<string> references, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(expected);
        token.ThrowIfCancellationRequested();
        if (!Matches(workspace, store) || expected.WorkspaceId != workspace.Value)
            return Result(LearningSourceReferenceStatus.WorkspaceMismatch);
        if (!WorkspaceLearningSourceReferences.TryCreate(workspace.Value, expected.Owner, references, out var replacement))
            return Result(LearningSourceReferenceStatus.Invalid);
        return store.SaveAsync(expected, replacement!, token);
    }

    private static bool Matches(WorkspaceId workspace, IWorkspaceLearningSourceReferenceStore store) =>
        !string.IsNullOrEmpty(workspace.Value) && workspace.Value == store.WorkspaceId;
    private static Task<LearningSourceReferenceResult> Result(LearningSourceReferenceStatus status) =>
        Task.FromResult(new LearningSourceReferenceResult(status, null));
}
