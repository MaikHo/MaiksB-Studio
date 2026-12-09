using MaiksB.Studio.Core.Sources;
using System.Collections.ObjectModel;

namespace MaiksB.Studio.ViewModels;

/// <summary>Hierarchical presentation row derived from one bounded source listing.</summary>
public sealed class SourceBrowserTreeNode
{
    internal SourceBrowserTreeNode(string name, string relativePath, MarkdownDocumentCandidate? candidate)
    {
        Name = name;
        RelativePath = relativePath;
        Candidate = candidate;
    }

    /// <summary>Visible file or directory name; never an absolute path.</summary>
    public string Name { get; }
    /// <summary>Canonical relative path for a file, or relative directory path for a folder.</summary>
    public string RelativePath { get; }
    /// <summary>The original listed candidate for file nodes; null for directories.</summary>
    public MarkdownDocumentCandidate? Candidate { get; }
    /// <summary>Bounded metadata length, or empty for directories.</summary>
    public long? Length => Candidate?.Length;
    /// <summary>Localized-independent byte length suitable for a compact metadata column.</summary>
    public string LengthLabel => Candidate is null ? string.Empty : $"{Candidate.Length} B";
    /// <summary>Child folders and files from the same authorized listing.</summary>
    public ObservableCollection<SourceBrowserTreeNode> Children { get; } = new();
}
