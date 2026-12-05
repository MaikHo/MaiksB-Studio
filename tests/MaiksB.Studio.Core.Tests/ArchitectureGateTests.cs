using System.Text.Json;
using System.Xml.Linq;

namespace MaiksB.Studio.Core.Tests;

public sealed class ArchitectureGateTests
{
    private static readonly string[] Forbidden = ["Avalonia", "Microsoft.Data.Sqlite"];
    private static readonly string[] ForbiddenProjects = ["MaiksB.Studio.Infrastructure"];

    [Fact]
    public void ProductionGraph_KeepsCoreFreeOfUiAndStorageDependencies()
    {
        var root = FindRepositoryRoot();
        var projects = Directory.GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(root, "tests"), "*.csproj", SearchOption.AllDirectories))
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), path => ReadProject(root, path));

        Assert.Equal(new[] { "MaiksB.Studio.Core", "MaiksB.Studio.Infrastructure" },
            projects["MaiksB.Studio"].ProjectReferences.Order().ToArray());
        Assert.Equal(new[] { "MaiksB.Studio.Core" }, projects["MaiksB.Studio.Infrastructure"].ProjectReferences);
        Assert.Empty(FindForbidden("MaiksB.Studio.Core", projects));
        Assert.DoesNotContain("Avalonia", projects["MaiksB.Studio.Infrastructure"].Packages, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Microsoft.Data.Sqlite", projects["MaiksB.Studio.Infrastructure"].Packages);
        Assert.DoesNotContain("Microsoft.Data.Sqlite", projects["MaiksB.Studio"].DirectPackages);
        Assert.Equal(new[] { "MaiksB.Studio.Core" }, projects["MaiksB.Studio.Core.Tests"].ProjectReferences);
        Assert.Empty(projects["MaiksB.Studio.Core.Tests"].Packages.Intersect(Forbidden, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Gate_ReportsDirectAndTransitiveForbiddenReferencesWithPaths()
    {
        var fixture = new Dictionary<string, ProjectNode>(StringComparer.Ordinal)
        {
            ["Core"] = new(new HashSet<string>(["Avalonia"], StringComparer.OrdinalIgnoreCase), new HashSet<string>(), []),
            ["CoreThroughUi"] = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(), ["Adapter"]),
            ["Adapter"] = new(new HashSet<string>(["Microsoft.Data.Sqlite"], StringComparer.OrdinalIgnoreCase), new HashSet<string>(), []),
            ["CoreToInfrastructure"] = new(new HashSet<string>(), new HashSet<string>(), ["MaiksB.Studio.Infrastructure"])
        };

        Assert.Contains("Core -> Avalonia", FindForbidden("Core", fixture));
        Assert.Contains("CoreThroughUi -> Adapter -> Microsoft.Data.Sqlite", FindForbidden("CoreThroughUi", fixture));
        Assert.Contains("CoreToInfrastructure -> MaiksB.Studio.Infrastructure", FindForbidden("CoreToInfrastructure", fixture));
    }

    private static ProjectNode ReadProject(string root, string path)
    {
        var document = XDocument.Load(path);
        var references = document.Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, (string)element.Attribute("Include")!))))
            .Distinct(StringComparer.Ordinal).ToArray();
        var directPackages = document.Descendants("PackageReference")
            .Select(element => (string)element.Attribute("Include")!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var packageAssets = Path.Combine(Path.GetDirectoryName(path)!, "obj", "project.assets.json");
        var packages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(packageAssets))
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(packageAssets));
            foreach (var library in json.RootElement.GetProperty("libraries").EnumerateObject())
                if (library.Value.GetProperty("type").GetString() == "package")
                    packages.Add(library.Name.Split('/')[0]);
        }
        return new ProjectNode(packages, directPackages, references);
    }

    private static IReadOnlyList<string> FindForbidden(string start, IReadOnlyDictionary<string, ProjectNode> graph)
    {
        var found = new List<string>();
        Visit(start, start, new HashSet<string>(StringComparer.Ordinal));
        return found;

        void Visit(string current, string path, HashSet<string> visited)
        {
            if (!visited.Add(current) || !graph.TryGetValue(current, out var node)) return;
            foreach (var package in node.Packages)
                if (Forbidden.Contains(package, StringComparer.OrdinalIgnoreCase)) found.Add($"{path} -> {package}");
            foreach (var reference in node.ProjectReferences)
            {
                if (ForbiddenProjects.Contains(reference, StringComparer.Ordinal)) found.Add($"{path} -> {reference}");
                Visit(reference, $"{path} -> {reference}", visited);
            }
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MaiksB.Studio.sln"))) return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Repository root was not found from the test output directory.");
    }

    private sealed record ProjectNode(IReadOnlySet<string> Packages, IReadOnlySet<string> DirectPackages,
        IReadOnlyList<string> ProjectReferences);
}
