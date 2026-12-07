using System.Diagnostics;
using System.Text.Json;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

if (args.Length != 1 || !int.TryParse(args[0], out var size) || size is < 2 or > 10000)
    throw new ArgumentException("Genau eine Quellenzahl von 2 bis 10.000 angeben.");

const int warmup = 4;
const int repeats = 25;
var root = Directory.CreateTempSubdirectory("bs-browse-");
try
{
    var source = root.CreateSubdirectory("source").FullName;
    File.WriteAllText(Path.Combine(source, "index.md"), "# Index\n[Guide](guide.md)\n");
    File.WriteAllText(Path.Combine(source, "guide.md"), "# Guide\n");
    for (var i = 2; i < size; i++)
    {
        var dir = Directory.CreateDirectory(Path.Combine(source, $"d{i / 100:000}"));
        File.WriteAllText(Path.Combine(dir.FullName, $"file{i:00000}.md"), new string('x', 1000));
    }

    var session = await new WorkspaceStoreFactory().OpenAsync(root.CreateSubdirectory("work").FullName,
        WorkspaceId.Create(), default);
    var grant = new SourceGrant(WorkspaceId.Create().Value, source, true);
    await session.GrantSourceAsync(session.Id, grant.SourceId, grant.Root, default);
    SourceGrant[] scope = [grant];
    var port = new CountedBrowser(new MarkdownSourceScanner());
    var browser = new BrowseSourceDocuments(port);
    var series = new Dictionary<string, List<(double Ms, long Bytes)>>()
    {
        ["Auswahl"] = [], ["Öffnen"] = [], ["Link"] = [], ["Zurück"] = []
    };

    async Task<T> Measure<T>(string phase, Func<Task<T>> action, int expectedReads, bool record)
    {
        var lists = port.Lists;
        var opens = port.Opens;
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        var started = Stopwatch.GetTimestamp();
        var result = await action();
        var ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - bytes;
        Check(port.Lists - lists == 1 && port.Opens - opens == expectedReads, $"Adaptervertrag: {phase}");
        if (record) series[phase].Add((ms, allocated));
        return result;
    }

    for (var i = -warmup; i < repeats; i++)
    {
        var listing = await Measure("Auswahl", () => browser.ListAsync(session, session.Id, grant, scope), 0, i >= 0);
        Check(listing.Disposition == BrowseSourceDisposition.Complete && listing.Candidates.Count == size,
            $"Quellenliste: {listing.Disposition}, {listing.Candidates.Count}");
        var origin = listing.Candidates.Single(c => c.RelativePath == "index.md");
        var doc = await Measure("Öffnen", () => browser.OpenAsync(session, session.Id, grant, scope, origin), 1, i >= 0);
        Check(doc is { Disposition: BrowseSourceDisposition.Complete, Document.RelativePath: "index.md" }, "Öffnen");
        var linked = await Measure("Link", () => browser.OpenAsync(session, session.Id, grant, scope,
            BrowseSourceDocuments.ResolveRelativeTarget(origin.RelativePath, "guide.md", listing.Candidates)!), 1, i >= 0);
        Check(linked is { Disposition: BrowseSourceDisposition.Complete, Document.RelativePath: "guide.md" }, "Link");
        var back = await Measure("Zurück", () => browser.OpenAsync(session, session.Id, grant, scope,
            listing.Candidates.Single(c => c.RelativePath == origin.RelativePath)), 1, i >= 0);
        Check(back is { Disposition: BrowseSourceDisposition.Complete, Document.RelativePath: "index.md" }, "Zurück");
    }

    Check(!(await session.GetIndexedSourceIdsAsync(session.Id)).Any(), "kein FTS-Schreiben erwartet");
    static double Percentile(IEnumerable<double> values, double q)
    {
        var sorted = values.Order().ToArray();
        return sorted[(int)Math.Ceiling(sorted.Length * q) - 1];
    }
    using var process = Process.GetCurrentProcess();
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        size, warmup, repeats, port.Lists, port.Opens, peakRssMiB = process.PeakWorkingSet64 / (1024d * 1024d),
        measurements = series.Select(x => new
        {
            phase = x.Key,
            medianMs = Percentile(x.Value.Select(s => s.Ms), 0.5),
            p95Ms = Percentile(x.Value.Select(s => s.Ms), 0.95),
            allocationMedianKiB = Percentile(x.Value.Select(s => s.Bytes / 1024d), 0.5)
        })
    }));
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    root.Delete(recursive: true);
}

sealed class CountedBrowser(IMarkdownSourceBrowser inner) : IMarkdownSourceBrowser
{
    public int Lists { get; private set; }
    public int Opens { get; private set; }

    public Task<MarkdownDocumentListResult> ListAsync(string root, CancellationToken token = default)
    {
        Lists++;
        return inner.ListAsync(root, token);
    }

    public Task<MarkdownDocument?> OpenAsync(string root, MarkdownDocumentCandidate candidate, CancellationToken token = default)
    {
        Opens++;
        return inner.OpenAsync(root, candidate, token);
    }
}
