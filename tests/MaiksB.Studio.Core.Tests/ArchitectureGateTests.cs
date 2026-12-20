using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using MaiksB.Studio.Core.Research;
using MaiksB.Studio.Core.Search;

namespace MaiksB.Studio.Core.Tests;

public sealed class ArchitectureGateTests
{
    private const string CoreProjectName = "MaiksB.Studio.Core";
    private const string CoreTestProjectName = "MaiksB.Studio.Core.Tests";

    [Fact]
    public void ProductionGraph_EnforcesCurrentAssemblyAndPackageBoundaries()
    {
        var root = FindRepositoryRoot();
        var projects = Directory.GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(root, "tests"), "*.csproj", SearchOption.AllDirectories))
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), ReadProject, StringComparer.Ordinal);

        Assert.Equal(new[] { CoreProjectName, "MaiksB.Studio.Infrastructure" },
            projects["MaiksB.Studio"].ProjectReferences.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(new[] { CoreProjectName }, projects["MaiksB.Studio.Infrastructure"].ProjectReferences);
        Assert.Equal(new[] { CoreProjectName }, projects["MaiksB.Studio.Mcp"].ProjectReferences);
        Assert.Equal(new[] { CoreProjectName }, projects[CoreTestProjectName].ProjectReferences);
        Assert.Equal(new[] { CoreProjectName, "MaiksB.Studio.Infrastructure" },
            projects["MaiksB.Studio"].ResolvedProjectReferences.Order(StringComparer.OrdinalIgnoreCase).ToArray());
        Assert.Equal(new[] { CoreProjectName }, projects["MaiksB.Studio.Infrastructure"].ResolvedProjectReferences);
        Assert.Equal(new[] { CoreProjectName }, projects["MaiksB.Studio.Mcp"].ResolvedProjectReferences);
        Assert.Equal(new[] { CoreProjectName }, projects[CoreTestProjectName].ResolvedProjectReferences);

        Assert.Empty(GetCoreBoundaryViolations(projects[CoreProjectName]));
        AssertFrameworkOnlyAssemblyReferences(typeof(SearchDocuments).Assembly);
        AssertFrameworkOnlyAssemblyReferences(typeof(ResearchExperimentCsv).Assembly);
        AssertNoUiOrPersistenceReferences(projects[CoreTestProjectName], typeof(ArchitectureGateTests).Assembly);
        AssertNoAvaloniaReferences(projects["MaiksB.Studio.Infrastructure"]);
        Assert.Contains("Microsoft.Data.Sqlite", projects["MaiksB.Studio.Infrastructure"].ResolvedPackages);
        Assert.DoesNotContain("Microsoft.Data.Sqlite", projects["MaiksB.Studio"].DirectPackageReferences);
        Assert.Contains("ModelContextProtocol", projects["MaiksB.Studio.Mcp"].DirectPackageReferences);
        Assert.DoesNotContain("MaiksB.Studio.Infrastructure", projects["MaiksB.Studio.Mcp"].ResolvedProjectReferences);
        Assert.DoesNotContain("Microsoft.Data.Sqlite", projects["MaiksB.Studio.Mcp"].ResolvedPackages);
    }

    [Fact]
    public void ReconciliationSession_DoesNotRequireSourceGrantWrites()
    {
        var port = typeof(MaiksB.Studio.Core.Workspaces.IWorkspaceReconciliationSession);

        Assert.False(typeof(MaiksB.Studio.Core.Sources.ISourceGrantStore).IsAssignableFrom(port));
        Assert.Equal(new[] { "IndexCompleteSourceAsync", "ReadSourceGrantsAsync", "get_WorkspaceId" },
            GetPortMemberNames(port));
    }

    [Fact]
    public void WorkspaceSession_DoesNotExposeTestOnlyEnabledGrantRead()
    {
        Assert.DoesNotContain("GetEnabledSourcesAsync",
            GetPortMemberNames(typeof(MaiksB.Studio.Core.Workspaces.IWorkspaceSession)));
    }

    [Fact]
    public void SourceReconcilerPort_ContainsOnlyLifetimeAndReconciliationOperations()
    {
        Assert.Equal(new[] { "Activate", "Dispose", "DisposeAsync", "ReconcileAsync" },
            GetPortMemberNames(typeof(MaiksB.Studio.Core.Workspaces.ISourceReconciler)));
    }

    [Fact]
    public void WorkspaceResourcesPort_ContainsWatcherLifecycleAndNonblockingRetirement()
    {
        Assert.Equal(new[]
        {
            "Activate", "Dispose", "DisposeAsync", "get_IsDisposed", "get_IsRetired", "get_Session", "get_UnavailableSourceIds",
            "GetReconciler", "Retire", "StopAndDrainSourceAsync", "StopWatchersAsync", "TryAddReconciler"
        }.Order(StringComparer.Ordinal), GetPortMemberNames(typeof(MaiksB.Studio.Core.Workspaces.IWorkspaceResources)));
    }

    [Fact]
    public void Parser_RejectsAvaloniaBaseAssetsAndMissingRestoreAssets()
    {
        using var temporary = new TemporaryDirectory();
        var projectPath = Path.Combine(temporary.Path, "MaiksB.Studio.Core.csproj");
        File.WriteAllText(projectPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup><PackageReference Include="Example.Adapter" Version="1.0.0" /></ItemGroup>
              <ItemGroup><Reference Include="Example.Raw.Library" /></ItemGroup>
            </Project>
            """);

        var assetsPath = Path.Combine(temporary.Path, "obj", "project.assets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(assetsPath)!);
        File.WriteAllText(assetsPath, """
            {
              "targets": { "net10.0": {
                "Example.Adapter/1.0.0": { "type": "package", "dependencies": { "Avalonia.Base": "11.3.9" } },
                "Avalonia.Base/11.3.9": { "type": "package", "compile": { "ref/net8.0/Avalonia.Base.dll": {} } }
              } },
              "libraries": {
                "Example.Adapter/1.0.0": { "type": "package", "path": "example.adapter/1.0.0" },
                "Avalonia.Base/11.3.9": { "type": "package", "path": "avalonia.base/11.3.9" }
              },
              "project": { "frameworks": { "net10.0": { "frameworkReferences": { "Microsoft.NETCore.App": { "privateAssets": "all" } } } } }
            }
            """);

        var project = ReadProject(projectPath);
        var violations = GetCoreBoundaryViolations(project);
        Assert.Equal(new[] { "Example.Adapter" }, project.DirectPackageReferences);
        Assert.Contains("Resolved external package: Avalonia.Base", violations);
        Assert.Contains("Resolved external assembly: Avalonia.Base", violations);
        Assert.Contains("Core Assembly Reference: Example.Raw.Library", violations);

        File.Delete(assetsPath);
        var error = Assert.Throws<InvalidOperationException>(() => ReadProject(projectPath));
        Assert.Contains("dotnet restore MaiksB.Studio.sln --locked-mode", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Gate_ReportsDirectForbiddenProjectPackageAndAssemblyEdges()
    {
        var direct = new ProjectFacts("Core", ["MaiksB.Studio.Infrastructure"], ["maiksb.studio.infrastructure"],
            ["Avalonia.Base"], ["Microsoft.Data.Sqlite"], [], ["net10.0"], ["net10.0"], [], ["Microsoft.NETCore.App"], []);
        var directFindings = GetCoreBoundaryViolations(direct);
        Assert.Contains(directFindings, item => item.Contains("Avalonia.Base", StringComparison.Ordinal));
        Assert.Contains(directFindings, item => item.Contains("Infrastructure", StringComparison.Ordinal));
        Assert.Contains(directFindings, item => item.Contains("Microsoft.Data.Sqlite", StringComparison.Ordinal));
        var foreignFramework = direct with
        {
            DeclaredTargetFrameworks = ["net8.0"],
            TargetFrameworks = ["net8.0"],
            DeclaredFrameworkReferences = ["Microsoft.AspNetCore.App"],
            ResolvedFrameworkReferences = ["Microsoft.AspNetCore.App"]
        };
        Assert.Contains(GetCoreBoundaryViolations(foreignFramework), item => item.Contains("Foreign framework", StringComparison.Ordinal));

        Assert.True(IsUiOrPersistenceReference("SQLitePCLRaw.core"));
        Assert.True(IsUiOrPersistenceReference("Microsoft.Data.Sqlite.Core"));
        Assert.True(IsUiOrPersistenceReference("Avalonia.Controls"));
        Assert.False(IsUiOrPersistenceReference("xunit.assert"));
        Assert.Contains(directFindings, item => item.Contains("Microsoft.Data.Sqlite", StringComparison.Ordinal));
    }

    private static ProjectFacts ReadProject(string path)
    {
        var assetsPath = Path.Combine(Path.GetDirectoryName(path)!, "obj", "project.assets.json");
        if (!File.Exists(assetsPath))
            throw new InvalidOperationException($"Required NuGet restore assets are missing for {Path.GetFileName(path)} at obj/project.assets.json. Run dotnet restore MaiksB.Studio.sln --locked-mode before the architecture gate.");

        XDocument projectDocument;
        JsonDocument assets;
        try
        {
            projectDocument = XDocument.Load(path);
            if (projectDocument.Root?.Name.LocalName != "Project")
                throw new InvalidOperationException($"{Path.GetFileName(path)} does not contain an MSBuild Project root element.");
            assets = JsonDocument.Parse(File.ReadAllBytes(assetsPath));
        }
        catch (Exception error) when (error is IOException or JsonException or System.Xml.XmlException)
        {
            throw new InvalidOperationException($"Cannot read the project or its NuGet restore assets for {Path.GetFileName(path)}.", error);
        }

        using (assets)
        {
            var projectReferences = ElementsByLocalName(projectDocument, "ProjectReference")
                .Select(element => Path.GetFileNameWithoutExtension(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, RequiredInclude(element, path)))))
                .Distinct(StringComparer.Ordinal).ToArray();
            var directPackageReferences = ElementsByLocalName(projectDocument, "PackageReference")
                .Select(element => RequiredInclude(element, path)).ToArray();
            var explicitAssemblyReferences = ElementsByLocalName(projectDocument, "Reference")
                .Select(element => RequiredInclude(element, path)).ToArray();
            var declaredFrameworkReferences = ElementsByLocalName(projectDocument, "FrameworkReference")
                .Select(element => RequiredInclude(element, path)).ToArray();
            var declaredTargetFrameworks = ElementsByLocalName(projectDocument, "TargetFramework")
                .Concat(ElementsByLocalName(projectDocument, "TargetFrameworks"))
                .SelectMany(element => element.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Distinct(StringComparer.Ordinal).ToArray();

            var root = assets.RootElement;
            if (!root.TryGetProperty("targets", out var targets) || targets.ValueKind != JsonValueKind.Object || targets.EnumerateObject().Count() == 0 ||
                !root.TryGetProperty("libraries", out var libraries) || libraries.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("project", out var resolvedProject) ||
                !resolvedProject.TryGetProperty("frameworks", out var frameworks) || frameworks.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"NuGet restore assets for {Path.GetFileName(path)} are incomplete; run locked restore before the architecture gate.");

            var resolvedPackages = libraries.EnumerateObject()
                .Where(library => library.Value.TryGetProperty("type", out var type) && type.GetString() == "package")
                .Select(library => library.Name.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var resolvedProjectReferences = libraries.EnumerateObject()
                .Where(library => library.Value.TryGetProperty("type", out var type) && type.GetString() == "project")
                .Select(library => library.Name.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var targetFrameworks = frameworks.EnumerateObject().Select(item => item.Name.Split('/')[0])
                .Distinct(StringComparer.Ordinal).ToArray();
            var resolvedFrameworkReferences = frameworks.EnumerateObject()
                .Where(item => item.Value.TryGetProperty("frameworkReferences", out _))
                .SelectMany(item => item.Value.GetProperty("frameworkReferences").EnumerateObject().Select(reference => reference.Name))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var resolvedAssemblyReferences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in targets.EnumerateObject())
            foreach (var library in target.Value.EnumerateObject())
            {
                if (!library.Value.TryGetProperty("compile", out var compile) || compile.ValueKind != JsonValueKind.Object) continue;
                foreach (var asset in compile.EnumerateObject())
                {
                    var fileName = Path.GetFileNameWithoutExtension(asset.Name);
                    if (fileName.Length > 0 && fileName != "_._") resolvedAssemblyReferences.Add(fileName);
                }
            }

            return new ProjectFacts(Path.GetFileNameWithoutExtension(path), projectReferences, resolvedProjectReferences, directPackageReferences,
                explicitAssemblyReferences, resolvedPackages, declaredTargetFrameworks, targetFrameworks, declaredFrameworkReferences,
                resolvedFrameworkReferences, resolvedAssemblyReferences.ToArray());
        }
    }

    private static string[] GetPortMemberNames(Type port) => port.GetInterfaces().Prepend(port)
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Select(method => method.Name)
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToArray();

    private static IEnumerable<XElement> ElementsByLocalName(XContainer document, string localName) =>
        document.Descendants().Where(element => element.Name.LocalName == localName);

    private static string RequiredInclude(XElement element, string projectPath) =>
        (string?)element.Attribute("Include") ??
        throw new InvalidOperationException($"An {element.Name.LocalName} entry in {Path.GetFileName(projectPath)} has no Include attribute.");

    private static IReadOnlyList<string> GetCoreBoundaryViolations(ProjectFacts project)
    {
        var violations = new List<string>();
        if (project.ProjectReferences.Length > 0)
            violations.AddRange(project.ProjectReferences.Select(reference => $"Core project reference: {reference}"));
        if (project.ResolvedProjectReferences.Length > 0)
            violations.AddRange(project.ResolvedProjectReferences.Select(reference => $"Resolved Core project reference: {reference}"));
        if (project.DirectPackageReferences.Length > 0)
            violations.AddRange(project.DirectPackageReferences.Select(reference => $"Core PackageReference: {reference}"));
        if (project.ExplicitAssemblyReferences.Length > 0)
            violations.AddRange(project.ExplicitAssemblyReferences.Select(reference => $"Core Assembly Reference: {reference}"));
        if (project.ResolvedPackages.Length > 0)
            violations.AddRange(project.ResolvedPackages.Select(reference => $"Resolved external package: {reference}"));
        if (project.DeclaredTargetFrameworks.Length != 1 || project.DeclaredTargetFrameworks[0] != "net10.0" ||
            project.TargetFrameworks.Length != 1 || project.TargetFrameworks[0] != "net10.0" ||
            !project.DeclaredTargetFrameworks.SequenceEqual(project.TargetFrameworks, StringComparer.Ordinal))
            violations.Add($"Unexpected Core target frameworks: {string.Join(", ", project.TargetFrameworks)}");
        var foreignFrameworkReferences = project.DeclaredFrameworkReferences.Where(reference => reference != "Microsoft.NETCore.App")
            .Concat(project.ResolvedFrameworkReferences.Where(reference => reference != "Microsoft.NETCore.App"))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        violations.AddRange(foreignFrameworkReferences.Select(reference => $"Foreign framework reference: {reference}"));
        if (!project.ResolvedFrameworkReferences.Contains("Microsoft.NETCore.App", StringComparer.OrdinalIgnoreCase))
            violations.Add("Missing expected .NET framework reference: Microsoft.NETCore.App");
        violations.AddRange(project.ResolvedAssemblyReferences.Where(IsUiOrPersistenceReference)
            .Select(reference => $"Resolved external assembly: {reference}"));
        return violations;
    }

    private static void AssertFrameworkOnlyAssemblyReferences(Assembly assembly)
    {
        var nonFramework = assembly.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty)
            .Where(name => name != "netstandard" && name != "System" && !name.StartsWith("System.", StringComparison.Ordinal))
            .ToArray();
        Assert.Empty(nonFramework);
    }

    private static void AssertNoUiOrPersistenceReferences(ProjectFacts project, Assembly? assembly)
    {
        var references = project.DirectPackageReferences.Concat(project.ResolvedPackages)
            .Concat(project.ExplicitAssemblyReferences).Concat(project.ResolvedAssemblyReferences)
            .Where(IsUiOrPersistenceReference).ToList();
        if (assembly is not null)
            references.AddRange(assembly.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty)
                .Where(IsUiOrPersistenceReference));
        Assert.Empty(references);
    }

    private static void AssertNoAvaloniaReferences(ProjectFacts project)
    {
        var references = project.DirectPackageReferences.Concat(project.ResolvedPackages)
            .Concat(project.ExplicitAssemblyReferences).Concat(project.ResolvedAssemblyReferences)
            .Where(IsAvaloniaReference);
        Assert.Empty(references);
    }

    private static bool IsUiOrPersistenceReference(string name) => IsAvaloniaReference(name) ||
        name.StartsWith("Microsoft.Data.Sqlite", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("SQLite", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("System.Data.SQLite", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Microsoft.EntityFrameworkCore.Sqlite", StringComparison.OrdinalIgnoreCase);

    private static bool IsAvaloniaReference(string name) => name.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase);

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

    private sealed record ProjectFacts(string Name, string[] ProjectReferences, string[] ResolvedProjectReferences,
        string[] DirectPackageReferences, string[] ExplicitAssemblyReferences, string[] ResolvedPackages,
        string[] DeclaredTargetFrameworks, string[] TargetFrameworks,
        string[] DeclaredFrameworkReferences, string[] ResolvedFrameworkReferences, string[] ResolvedAssemblyReferences);

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MaiksB.Core.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }
        public string Path { get; }
        public void Dispose() { if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true); }
    }
}
