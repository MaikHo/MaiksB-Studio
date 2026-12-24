namespace MaiksB.Studio.Core.LearningPaths;

/// <summary>A manually authored learning path stored as authoritative workspace data.</summary>
public sealed record WorkspaceLearningPath
{
    /// <summary>Maximum length of a displayed path name.</summary>
    public const int MaximumNameLength = 120;

    private WorkspaceLearningPath(string id, string name, DateTimeOffset createdAtUtc)
    {
        Id = id;
        Name = name;
        CreatedAtUtc = createdAtUtc;
    }

    /// <summary>Stable independent identifier for the path.</summary>
    public string Id { get; }

    /// <summary>User-authored display name.</summary>
    public string Name { get; }

    /// <summary>UTC instant when the path was created.</summary>
    public DateTimeOffset CreatedAtUtc { get; }

    /// <summary>Returns this path with a validated display name while preserving its identity and creation time.</summary>
    /// <param name="name">The requested display name; surrounding whitespace is trimmed like creation.</param>
    public WorkspaceLearningPath Rename(string name)
    {
        ValidateName(name);
        return new WorkspaceLearningPath(Id, name.Trim(), CreatedAtUtc);
    }

    /// <summary>Creates a path with a fresh identifier after validating its name.</summary>
    public static WorkspaceLearningPath Create(string name)
    {
        ValidateName(name);
        var now = DateTimeOffset.UtcNow;
        return new WorkspaceLearningPath(Guid.NewGuid().ToString("N"), name.Trim(), now);
    }

    /// <summary>Validates and reconstructs a stored path.</summary>
    public static bool TryCreateStored(string id, string name, long createdAtUtcTicks,
        out WorkspaceLearningPath? path)
    {
        path = null;
        if (!Guid.TryParseExact(id, "N", out var parsedId) ||
            !string.Equals(parsedId.ToString("N"), id, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(name) || name.Length > MaximumNameLength ||
            !string.Equals(name, name.Trim(), StringComparison.Ordinal) ||
            createdAtUtcTicks < DateTimeOffset.MinValue.UtcTicks ||
            createdAtUtcTicks > DateTimeOffset.MaxValue.UtcTicks)
            return false;

        path = new WorkspaceLearningPath(id, name, new DateTimeOffset(createdAtUtcTicks, TimeSpan.Zero));
        return true;
    }

    private static void ValidateName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaximumNameLength)
            throw new ArgumentException("Der Lernpfadname muss zwischen 1 und 120 Zeichen enthalten.", nameof(name));
    }
}
