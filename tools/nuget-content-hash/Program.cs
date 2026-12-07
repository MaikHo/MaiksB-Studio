using System.Text.Json;
using NuGet.Packaging;

if (args.Length == 0)
{
    Console.Error.WriteLine("Pass one or more .nupkg paths.");
    return 2;
}

var results = new List<object>(args.Length);
foreach (var path in args)
{
    using var reader = new PackageArchiveReader(path);
    var contentHash = reader.GetContentHash(CancellationToken.None, () => "SHA512");
    results.Add(new { archive = Path.GetFullPath(path), contentHash });
}

Console.WriteLine($"NUGET_HASHES:{JsonSerializer.Serialize(results)}");
return 0;
