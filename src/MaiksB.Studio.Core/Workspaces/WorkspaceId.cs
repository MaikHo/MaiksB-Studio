namespace MaiksB.Studio.Core.Workspaces;

/// <summary>Stable opaque identifier used as the only workspace directory component.</summary>
public readonly record struct WorkspaceId
{
    private WorkspaceId(string value) => Value = value;

    /// <summary>Canonical lowercase UUID without separators.</summary>
    public string Value { get; }

    /// <summary>Creates a new random workspace identifier.</summary>
    public static WorkspaceId Create() => new(Guid.NewGuid().ToString("N"));

    /// <summary>Parses only canonical identifiers, preventing path syntax from entering storage.</summary>
    public static WorkspaceId Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length != 32 || !Guid.TryParseExact(value, "N", out var parsed) ||
            !string.Equals(parsed.ToString("N"), value, StringComparison.Ordinal))
            throw new ArgumentException("Die Workspace-ID muss eine kanonische UUID sein.", nameof(value));
        return new WorkspaceId(value);
    }

    /// <summary>Tests whether a string is already in canonical workspace identity form.</summary>
    public static bool TryParse(string? value, out WorkspaceId id)
    {
        if (value is not null)
        {
            try
            {
                id = Parse(value);
                return true;
            }
            catch (ArgumentException) { }
        }
        id = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}
