using System.Security.Cryptography;
using System.Text;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Infrastructure.Sources;
using MaiksB.Studio.Persistence;

namespace MaiksB.Studio.Tests;

public sealed class MarkdownEditSnapshotTests
{
    [Theory, Trait("Suite", "Integration")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EditOpenRechecksGrantAndExactBytesWithoutChangingFile(bool bom)
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var path = Path.Combine(root, "note.md");
        const string text = "## Größe\r\n**fett**\n:::unknown\r\n[Link](../a.md)\n😀 e\u0301\t";
        var bytes = (bom ? Encoding.UTF8.GetPreamble() : Array.Empty<byte>()).Concat(Encoding.UTF8.GetBytes(text)).ToArray();
        // Encoding.UTF8.GetPreamble normally returns EF BB BF; deliberately test exact bytes rather than writer defaults.
        if (bom) Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        await File.WriteAllBytesAsync(path, bytes);
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var scanner = new MarkdownSourceScanner();
        var browse = new BrowseSourceDocuments(scanner);
        var listed = Assert.Single((await browse.ListAsync(session, id.Value, ro, [ro])).Candidates);
        var opened = await browse.OpenAsync(session, id.Value, ro, [ro], listed);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>(opened.OpenedDocumentIdentity);
        var edit = new OpenMarkdownEditSnapshot(scanner, scanner);
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized,
            (await edit.ExecuteAsync(session, id.Value, identity, ro, [ro], true, () => true)).Disposition);
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized,
            (await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], false, () => true)).Disposition);
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized,
            (await edit.ExecuteAsync(session, id.Value, identity, rw, [rw, rw], true, () => true)).Disposition);
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized,
            (await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => false)).Disposition);
        var snapshot = Assert.IsType<MarkdownEditSnapshot>((await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true)).Snapshot);
        Assert.Equal(text, snapshot.Content);
        Assert.Equal(bom, snapshot.HasUtf8Bom);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), snapshot.ByteRevision);
        Assert.Equal(identity, snapshot.Identity);
        Assert.Equal(rw, snapshot.Grant);
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
            Assert.NotNull(snapshot.NativeIdentity);
        else Assert.Null(snapshot.NativeIdentity);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        // A same-length external edit must not be presented as the previously opened revision.
        var changed = bytes.ToArray(); changed[bom ? 3 : 0] = (byte)'!';
        await File.WriteAllBytesAsync(path, changed);
        var conflict = await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true);
        Assert.Equal(MarkdownEditOpenDisposition.Conflict, conflict.Disposition);
        Assert.Null(conflict.Snapshot);
        Assert.Equal(changed, await File.ReadAllBytesAsync(path));
        await session.DisableGrantAsync(rw, default);
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized,
            (await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true)).Disposition);
    }

    [Theory, Trait("Suite", "Unit")]
    [InlineData(".git/tracked.md", false)]
    [InlineData(".SSH/key.md", false)]
    [InlineData("nested/secrets.md", false)]
    [InlineData(".env.test.md", false)]
    [InlineData("notes/.env/guide.md", false)]
    [InlineData("notes/.ENV.local/deep/guide.md", false)]
    [InlineData("notes/credentials/guide.md", false)]
    [InlineData("notes/SECRET.TXT/guide.md", false)]
    [InlineData("notes/id_rsa/guide.md", false)]
    [InlineData("notes/credentials-guide/guide.md", true)]
    [InlineData("../note.md", false)]
    [InlineData("note.txt", false)]
    [InlineData("nested/CON.md", false)]
    [InlineData("nested/guide.md", true)]
    [InlineData("Über sicht.MARKDOWN", true)]
    public void EditorPathPolicyRejectsProtectedNamesBeforeInfrastructure(string path, bool allowed) =>
        Assert.Equal(allowed, MarkdownEditPathPolicy.IsAllowed(path));

    [Fact, Trait("Suite", "Integration")]
    public async Task ProtectedPathsRemainExcludedAfterExplicitReadWriteGrantAndAtDirectByteBoundary()
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        Directory.CreateDirectory(Path.Combine(root, ".ssh"));
        var forbidden = new[] { ".git/tracked.md", ".ssh/key.md", "secrets.md", ".env.test.md", "a.txt" };
        foreach (var name in forbidden)
            await File.WriteAllTextAsync(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)), "synthetic");
        await File.WriteAllTextAsync(Path.Combine(root, "safe.md"), "# safe");
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        var scanner = new MarkdownSourceScanner();
        var listed = await new BrowseSourceDocuments(scanner).ListAsync(session, id.Value, rw, [rw]);
        Assert.Equal("safe.md", Assert.Single(listed.Candidates).RelativePath);
        foreach (var name in forbidden)
        {
            Assert.Null(await scanner.ReadEditBytesAsync(root, new MarkdownDocumentCandidate(name, 9), default));
            // The existing direct read path also rejects protected candidates; TXT is outside this scanner's format scope.
            Assert.Null(await scanner.OpenAsync(root, new MarkdownDocumentCandidate(name, 9)));
            Assert.Equal("synthetic", await File.ReadAllTextAsync(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar))));
        }
        Assert.Null(await scanner.ReadEditBytesAsync(root, new MarkdownDocumentCandidate("../safe.md", 6), default));
        Assert.Null(await scanner.ReadEditBytesAsync(Path.Combine(root, ".git"), new MarkdownDocumentCandidate("tracked.md", 9), default));
        Assert.Equal("# safe", await File.ReadAllTextAsync(Path.Combine(root, "safe.md")));
    }

    [Theory, Trait("Suite", "Integration")]
    [InlineData("notes/credentials/guide.md")]
    [InlineData("notes/.ENV.local/deep/guide.md")]
    [InlineData("notes/secret.TXT/guide.md")]
    public async Task ProtectedAncestorCannotBecomeAnEditorTargetThroughReadWriteGrant(string relative)
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        const string text = "synthetic";
        await File.WriteAllTextAsync(path, text);
        await File.WriteAllTextAsync(Path.Combine(root, "safe.md"), "# safe");
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        var scanner = new MarkdownSourceScanner();
        var browse = new BrowseSourceDocuments(scanner);
        // Existing explicitly granted read-only browsing is unchanged; editor admission is stricter.
        var listing = await browse.ListAsync(session, id.Value, rw, [rw]);
        var candidate = Assert.Single(listing.Candidates, item => item.RelativePath == relative);
        var opened = await browse.OpenAsync(session, id.Value, rw, [rw], candidate);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>(opened.OpenedDocumentIdentity);
        Assert.Equal(text, opened.Document!.Content);
        var edit = new OpenMarkdownEditSnapshot(scanner, scanner);
        var rejected = await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true);
        Assert.Equal(MarkdownEditOpenDisposition.Unsupported, rejected.Disposition);
        Assert.Null(rejected.Snapshot);
        Assert.Null(await scanner.ReadEditBytesAsync(root, candidate, default));
        Assert.Null(await scanner.ReadBoundEditAsync(root, candidate, default));

        var safe = Assert.Single(listing.Candidates, item => item.RelativePath == "safe.md");
        var allowed = await browse.OpenAsync(session, id.Value, rw, [rw], safe);
        Assert.Equal(MarkdownEditOpenDisposition.Opened,
            (await edit.ExecuteAsync(session, id.Value, allowed.OpenedDocumentIdentity!, rw, [rw], true, () => true)).Disposition);
        Assert.Equal(text, await File.ReadAllTextAsync(path));
        Assert.Equal("# safe", await File.ReadAllTextAsync(Path.Combine(root, "safe.md")));
    }

    [Theory, Trait("Suite", "Integration")]
    [InlineData("credentials", false)]
    [InlineData("nested/.ENV.local/source", false)]
    [InlineData("secret.TXT", false)]
    [InlineData("credentials-guide", true)]
    public async Task EditorRootPolicyCannotBeBypassedByGrantingProtectedDirectory(string rootPath, bool allowed)
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, rootPath.Replace('/', Path.DirectorySeparatorChar))).FullName;
        const string text = "# synthetic";
        await File.WriteAllTextAsync(Path.Combine(root, "safe.md"), text);
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        var scanner = new MarkdownSourceScanner();
        var browse = new BrowseSourceDocuments(scanner);
        var candidate = Assert.Single((await browse.ListAsync(session, id.Value, rw, [rw])).Candidates);
        var opened = await browse.OpenAsync(session, id.Value, rw, [rw], candidate);
        Assert.Equal(text, opened.Document!.Content);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>(opened.OpenedDocumentIdentity);
        var result = await new OpenMarkdownEditSnapshot(scanner, scanner)
            .ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true);
        Assert.Equal(allowed ? MarkdownEditOpenDisposition.Opened : MarkdownEditOpenDisposition.Unsupported, result.Disposition);
        Assert.Equal(allowed, result.Snapshot is not null);
        Assert.Equal(allowed, await scanner.ReadEditBytesAsync(root, candidate, default) is not null);
        Assert.Equal(allowed, await scanner.ReadBoundEditAsync(root, candidate, default) is not null);
        Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(root, "safe.md")));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task RevocationDuringByteReadDiscardsContentAndNeverReturnsSnapshot()
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        const string text = "# safe";
        await File.WriteAllTextAsync(Path.Combine(root, "safe.md"), text);
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        var scanner = new MarkdownSourceScanner();
        var browse = new BrowseSourceDocuments(scanner);
        var candidate = Assert.Single((await browse.ListAsync(session, id.Value, rw, [rw])).Candidates);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>((await browse.OpenAsync(session, id.Value, rw, [rw], candidate)).OpenedDocumentIdentity);
        var gated = new BlockingReader(scanner);
        var task = new OpenMarkdownEditSnapshot(scanner, gated).ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true);
        await gated.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await session.DisableGrantAsync(rw, default);
        gated.Release.TrySetResult();
        var result = await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(MarkdownEditOpenDisposition.NotAuthorized, result.Disposition);
        Assert.Null(result.Snapshot);
        Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(root, "safe.md")));
    }

    [Theory, Trait("Suite", "Integration")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SavePreflightPreservesOnDiskOriginalAndRejectsLateExternalEdit(bool bom)
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var path = Path.Combine(root, "note.md");
        const string raw = "## original\r\n**fett**\n😀";
        const string draft = "## geändert\n:::unknown\r\n[Link](a.md)\n😀";
        var prefix = bom ? new byte[] { 0xEF, 0xBB, 0xBF } : [];
        var bytes = prefix.Concat(Encoding.UTF8.GetBytes(raw)).ToArray();
        await File.WriteAllBytesAsync(path, bytes);
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        var scanner = new MarkdownSourceScanner();
        var browse = new BrowseSourceDocuments(scanner);
        var listed = Assert.Single((await browse.ListAsync(session, id.Value, rw, [rw])).Candidates);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>((await browse.OpenAsync(session, id.Value, rw, [rw], listed)).OpenedDocumentIdentity);
        var edit = new OpenMarkdownEditSnapshot(scanner, scanner);
        var snapshot = Assert.IsType<MarkdownEditSnapshot>((await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true)).Snapshot);
        var prepare = new PrepareMarkdownSave(edit);
        var timeBefore = File.GetLastWriteTimeUtc(path);
        var result = await prepare.ExecuteAsync(session, id.Value, snapshot, [rw], draft, true, () => true);
        Assert.Equal(MarkdownSavePreparationDisposition.Prepared, result.Disposition);
        Assert.Equal(prefix.Concat(Encoding.UTF8.GetBytes(draft)), Assert.IsType<PreparedMarkdownSave>(result.Candidate).CopyBytes());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Equal(timeBefore, File.GetLastWriteTimeUtc(path));
        Assert.Single(Directory.GetFiles(root));
        bytes[bom ? 3 : 0] = (byte)'!';
        await File.WriteAllBytesAsync(path, bytes);
        var conflict = await prepare.ExecuteAsync(session, id.Value, snapshot, [rw], draft, true, () => true);
        Assert.Equal(MarkdownSavePreparationDisposition.Conflict, conflict.Disposition);
        Assert.Null(conflict.Candidate);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Single(Directory.GetFiles(root));
    }

    [Theory, Trait("Suite", "Integration")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoundSavePreflightRejectsSameBytesOnReplacedFileOrParent(bool replaceParent)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsWindows()) return;
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var parent = Directory.CreateDirectory(Path.Combine(root, "folder")).FullName;
        var path = Path.Combine(parent, "note.md");
        const string text = "## same bytes";
        await File.WriteAllTextAsync(path, text);
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        var scanner = new MarkdownSourceScanner();
        var browse = new BrowseSourceDocuments(scanner);
        var listed = Assert.Single((await browse.ListAsync(session, id.Value, rw, [rw])).Candidates);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>((await browse.OpenAsync(session, id.Value, rw, [rw], listed)).OpenedDocumentIdentity);
        var edit = new OpenMarkdownEditSnapshot(scanner, scanner);
        var snapshot = Assert.IsType<MarkdownEditSnapshot>((await edit.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true)).Snapshot);
        Assert.NotNull(snapshot.NativeIdentity);
        // Keep the displaced object alive so inode reuse cannot make this probe nondeterministic.
        if (replaceParent)
        {
            Directory.Move(parent, Path.Combine(fixture.Path, "displaced-parent"));
            Directory.CreateDirectory(parent);
        }
        else File.Move(path, Path.Combine(fixture.Path, "displaced.md"));
        await File.WriteAllTextAsync(path, text);
        var result = await new PrepareMarkdownSave(edit).ExecuteAsync(session, id.Value, snapshot, [rw], "# edited", true, () => true);
        Assert.Equal(MarkdownSavePreparationDisposition.Conflict, result.Disposition);
        Assert.Null(result.Candidate);
        Assert.Equal(text, await File.ReadAllTextAsync(path));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task BoundReadRejectsSymlinkAndHardlinkEvenWithIdenticalBytes()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var outside = Path.Combine(fixture.Path, "outside.md");
        await File.WriteAllTextAsync(outside, "safe");
        var alias = Path.Combine(root, "note.md");
        File.CreateSymbolicLink(alias, outside);
        var scanner = new MarkdownSourceScanner();
        Assert.Null(await scanner.ReadBoundEditAsync(root, new("note.md", 4), default));
        File.Delete(alias);
        Assert.Equal(0, LinkUnix(outside, alias));
        Assert.Null(await scanner.ReadBoundEditAsync(root, new("note.md", 4), default));
        Assert.Equal("safe", await File.ReadAllTextAsync(outside));
    }

    [Fact, Trait("Suite", "Integration")]
    public async Task WindowsBoundReadRejectsHardlinkReparseAncestorAndConcurrentWriter()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var outside = Path.Combine(fixture.Path, "outside.md");
        await File.WriteAllTextAsync(outside, "same");
        var path = Path.Combine(root, "note.md");
        var scanner = new MarkdownSourceScanner();
        Assert.True(CreateHardLinkW(path, outside, IntPtr.Zero));
        Assert.Null(await scanner.ReadBoundEditAsync(root, new("note.md", 4), default));
        File.Delete(path);
        await File.WriteAllTextAsync(path, "same");
        Assert.NotNull((await scanner.ReadBoundEditAsync(root, new("note.md", 4), default))?.NativeIdentity);
        using (var competingWriter = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.Null(await scanner.ReadBoundEditAsync(root, new("note.md", 4), default));
            Assert.Equal(4, competingWriter.Length);
        }
        Assert.Equal("same", await File.ReadAllTextAsync(path));
        Assert.Equal("same", await File.ReadAllTextAsync(outside));
        var externalFolder = Directory.CreateDirectory(Path.Combine(fixture.Path, "external")).FullName;
        await File.WriteAllTextAsync(Path.Combine(externalFolder, "note.md"), "same");
        var alias = Path.Combine(root, "alias");
        Directory.CreateSymbolicLink(alias, externalFolder);
        Assert.Null(await scanner.ReadBoundEditAsync(root, new("alias/note.md", 4), default));
        Assert.Null(await scanner.ReadBoundEditAsync(alias, new("note.md", 4), default));
        Assert.Equal("same", await File.ReadAllTextAsync(Path.Combine(externalFolder, "note.md")));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode,
        ExactSpelling = true, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string fileName, string existingFileName, IntPtr securityAttributes);

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int LinkUnix(
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string original,
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string alias);

    [Theory, Trait("Suite", "Integration")]
    [InlineData("success")]
    [InlineData("target-appears")]
    [InlineData("revoked")]
    [InlineData("cancelled")]
    [InlineData("source-target")]
    [InlineData("parent-replaced")]
    [InlineData("grant-added")]
    public async Task SeparateDraftCopyNeverReplacesOriginalOrAnExistingDestination(string scenario)
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var source = Path.Combine(root, "note.md");
        var outside = Directory.CreateDirectory(Path.Combine(fixture.Path, "copies")).FullName;
        var destination = scenario == "source-target" ? Path.Combine(root, "new.md") : Path.Combine(outside, "new.md");
        var original = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("## old\r\n")).ToArray();
        await File.WriteAllBytesAsync(source, original);
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(Path.Combine(fixture.Path, "workspace"), id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        var scanner = new MarkdownSourceScanner();
        var browse = new BrowseSourceDocuments(scanner);
        var listed = Assert.Single((await browse.ListAsync(session, id.Value, rw, [rw])).Candidates);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>((await browse.OpenAsync(session, id.Value, rw, [rw], listed)).OpenedDocumentIdentity);
        var snapshot = Assert.IsType<MarkdownEditSnapshot>((await new OpenMarkdownEditSnapshot(scanner, scanner)
            .ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true)).Snapshot);
        const string draft = "## geändert\n:::unknown\r\n😀";
        var expected = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(draft)).ToArray();
        // A separate copy remains possible after the original changed; it never replaces that newer stand.
        var externallyChanged = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("## newer")).ToArray();
        await File.WriteAllBytesAsync(source, externallyChanged);
        using var cancel = new CancellationTokenSource();
        session.DraftCopyStagedCheckpointOverride = () =>
        {
            if (scenario == "target-appears") File.WriteAllText(destination, "external copy");
            if (scenario == "revoked") session.DisableGrantAsync(rw, default).GetAwaiter().GetResult();
            if (scenario == "cancelled") cancel.Cancel();
            if (scenario == "parent-replaced" && (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
            {
                Directory.Move(outside, Path.Combine(fixture.Path, "displaced-output"));
                Directory.CreateDirectory(outside);
            }
            if (scenario == "grant-added") session.GrantSourceAsync(Guid.NewGuid().ToString("N"), outside).GetAwaiter().GetResult();
        };
        var result = await new ExportMarkdownDraftCopy().ExecuteAsync(session, session, snapshot, draft, destination,
            true, () => true, cancel.Token);
        if (OperatingSystem.IsWindows() && scenario != "source-target")
        {
            // No fallback to a path-only writer: the user chose strict source safety.
            Assert.Equal(MarkdownDraftCopyStatus.Unsupported, result);
            Assert.False(File.Exists(destination));
            Assert.Equal(externallyChanged, await File.ReadAllBytesAsync(source));
            return;
        }
        Assert.Equal(scenario switch
        {
            "success" => MarkdownDraftCopyStatus.Exported,
            "target-appears" => MarkdownDraftCopyStatus.DestinationExists,
            "revoked" => MarkdownDraftCopyStatus.NotAuthorized,
            "cancelled" => MarkdownDraftCopyStatus.Cancelled,
            "parent-replaced" => MarkdownDraftCopyStatus.NotAuthorized,
            _ => MarkdownDraftCopyStatus.DestinationNotAllowed
        }, result);
        Assert.Equal(externallyChanged, await File.ReadAllBytesAsync(source));
        if (scenario == "success")
        {
            Assert.Equal(expected, await File.ReadAllBytesAsync(destination));
            Assert.Equal(MarkdownDraftCopyStatus.DestinationExists, await new ExportMarkdownDraftCopy()
                .ExecuteAsync(session, session, snapshot, "different", destination, true, () => true));
            Assert.Equal(expected, await File.ReadAllBytesAsync(destination));
        }
        else if (scenario == "target-appears") Assert.Equal("external copy", await File.ReadAllTextAsync(destination));
        else Assert.False(File.Exists(destination));
        Assert.DoesNotContain(Directory.GetFiles(outside), file => Path.GetFileName(file).StartsWith(".maiksb-draft-copy-", StringComparison.Ordinal));
        Assert.Empty(Directory.GetDirectories(Path.Combine(fixture.Path, "workspace"), ".maiksb-draft-copy-*", SearchOption.AllDirectories));
        if (scenario == "parent-replaced")
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(fixture.Path, "displaced-output")));
    }

    [Theory, Trait("Suite", "Integration")]
    [InlineData("success")]
    [InlineData("changed-before-publication")]
    [InlineData("changed-after-preflight")]
    [InlineData("revoked")]
    [InlineData("cancelled")]
    [InlineData("missing-intent")]
    [InlineData("read-only-mode")]
    public async Task OriginalSaveUsesBoundExchangeAndRetainsDisplacedBytes(string scenario)
    {
        using var fixture = new TestDirectory();
        var root = Directory.CreateDirectory(Path.Combine(fixture.Path, "source")).FullName;
        var source = Path.Combine(root, "note.md");
        var managed = Path.Combine(fixture.Path, "workspace");
        var original = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("## old\r\n")).ToArray();
        await File.WriteAllBytesAsync(source, original);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(source, scenario == "read-only-mode" ? UnixFileMode.UserRead : UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var id = WorkspaceId.Create();
        var session = await WorkspaceStore.OpenAsync(managed, id);
        await session.GrantSourceAsync(Guid.NewGuid().ToString("N"), root);
        var ro = Assert.Single(await ((ISourceGrantStore)session).GetSourceGrantsAsync(id.Value, default));
        var rw = Assert.IsType<SourceGrant>((await ((ISourceAccessModeStore)session)
            .ChangeAccessModeAsync(id.Value, ro, SourceAccessMode.ReadWrite, default)).Grant);
        var scanner = new MarkdownSourceScanner();
        var browse = new BrowseSourceDocuments(scanner);
        var listed = Assert.Single((await browse.ListAsync(session, id.Value, rw, [rw])).Candidates);
        var identity = Assert.IsType<OpenedSourceDocumentIdentity>((await browse.OpenAsync(session, id.Value, rw, [rw], listed)).OpenedDocumentIdentity);
        var opener = new OpenMarkdownEditSnapshot(scanner, scanner);
        var snapshot = Assert.IsType<MarkdownEditSnapshot>((await opener.ExecuteAsync(session, id.Value, identity, rw, [rw], true, () => true)).Snapshot);
        const string draft = "## geändert\n:::unknown\r\n😀";
        var expected = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(draft)).ToArray();
        var external = Encoding.UTF8.GetBytes("external");
        using var cancel = new CancellationTokenSource();
        session.OriginalSaveStagedCheckpointOverride = () =>
        {
            if (scenario == "changed-before-publication") File.WriteAllBytes(source, external);
            if (scenario == "revoked") session.DisableGrantAsync(rw, default).GetAwaiter().GetResult();
            if (scenario == "cancelled") cancel.Cancel();
        };
        session.OriginalSaveBeforeExchangeOverride = () =>
        {
            if (scenario == "changed-after-preflight") File.WriteAllBytes(source, external);
        };
        var result = await new SaveMarkdownOriginal(new PrepareMarkdownSave(opener))
            .ExecuteAsync(session, session, snapshot, [rw], draft, scenario != "missing-intent", () => true, cancel.Token);
        if (result.Status == MarkdownOriginalSaveStatus.Unsupported && !OperatingSystem.IsWindows() && scenario != "read-only-mode")
        {
            using var native = UnixMarkdownTarget.Open(root, "note.md");
            var probePath = Path.Combine(managed, "synthetic-stage-probe.md");
            using (var probe = new FileStream(probePath, new FileStreamOptions { Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }))
            { probe.WriteByte(1); }
            using var probeTarget = UnixMarkdownTarget.Open(managed, "synthetic-stage-probe.md");
            Assert.Fail($"Unexpected Unsupported: {result.UnsupportedReason}; original {native.SyntheticMetadataProbe}; stage probe {probeTarget.SyntheticMetadataProbe}; same volume={native.Identity.Parent.Volume == probeTarget.Identity.Parent.Volume}");
        }
        if (scenario == "missing-intent") Assert.Equal(MarkdownOriginalSaveStatus.NotAuthorized, result.Status);
        else if (OperatingSystem.IsWindows()) Assert.Equal(MarkdownOriginalSaveStatus.Unsupported, result.Status);
        else if (scenario == "read-only-mode")
        { Assert.Equal(MarkdownOriginalSaveStatus.Unsupported, result.Status); Assert.Equal("owner-read-only", result.UnsupportedReason); }
        else Assert.Equal(scenario switch
        {
            "success" => MarkdownOriginalSaveStatus.Saved,
            "changed-before-publication" => MarkdownOriginalSaveStatus.Conflict,
            "changed-after-preflight" => MarkdownOriginalSaveStatus.ConflictAfterExchange,
            "revoked" => MarkdownOriginalSaveStatus.NotAuthorized,
            _ => MarkdownOriginalSaveStatus.Cancelled
        }, result.Status);
        if (result.Status == MarkdownOriginalSaveStatus.Saved)
        {
            Assert.NotNull(result.NativeIdentity);
            Assert.NotNull(result.RecoveryEntry);
            Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(managed, result.RecoveryEntry)));
            Assert.Equal(expected, await File.ReadAllBytesAsync(source));
            if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(source));
            var manifest = Path.Combine(managed, Path.GetDirectoryName(result.RecoveryEntry)!, "intent.json");
            if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(manifest));
            using var json = System.Text.Json.JsonDocument.Parse(await File.ReadAllBytesAsync(manifest));
            Assert.Equal("note.md", json.RootElement.GetProperty("RelativePath").GetString());
            Assert.Equal(snapshot.ByteRevision, json.RootElement.GetProperty("ExpectedByteRevision").GetString());
            Assert.Equal("intent-only", json.RootElement.GetProperty("State").GetString());
        }
        else if (result.Status == MarkdownOriginalSaveStatus.ConflictAfterExchange)
        {
            Assert.NotNull(result.RecoveryEntry);
            Assert.Null(result.NativeIdentity);
            Assert.Equal(external, await File.ReadAllBytesAsync(Path.Combine(managed, result.RecoveryEntry)));
            Assert.Equal(expected, await File.ReadAllBytesAsync(source));
        }
        else
        {
            Assert.Null(result.RecoveryEntry);
            Assert.Equal(scenario == "changed-before-publication" && !OperatingSystem.IsWindows() ? external : original,
                await File.ReadAllBytesAsync(source));
            Assert.Empty(Directory.GetDirectories(managed, ".maiksb-original-save-*"));
        }
    }

    [Fact, Trait("Suite", "Integration")]
    public void LinuxAnonymousCopyDoesNotExposeAStagingNameOnSupportedFilesystem()
    {
        if (!OperatingSystem.IsLinux() || !UnixMarkdownTarget.IsSupported) return;
        using var fixture = new TestDirectory();
        var managed = Directory.CreateDirectory(Path.Combine(fixture.Path, "workspace")).FullName;
        var outside = Directory.CreateDirectory(Path.Combine(fixture.Path, "copies")).FullName;
        // Independent capability probe: only established x64 Linux ABI and known unsupported responses.
        var fd = OpenAnonymousProbe(managed, 0x410000 | 0x80000 | 2, 384);
        if (fd < 0 && System.Runtime.InteropServices.Marshal.GetLastPInvokeError() is 21 or 22 or 95) return;
        Assert.True(fd >= 0);
        using (var probe = new Microsoft.Win32.SafeHandles.SafeFileHandle((IntPtr)fd, ownsHandle: true))
        {
            Assert.Throws<IOException>(() => UnixMarkdownTarget.RegularIdentity(probe));
            Assert.NotNull(UnixMarkdownTarget.AnonymousRegularIdentity(probe));
        }
        var named = Path.Combine(managed, "named.tmp");
        using (var file = new FileStream(named, FileMode.CreateNew, FileAccess.ReadWrite))
        {
            Assert.NotNull(UnixMarkdownTarget.RegularIdentity(file.SafeFileHandle));
            Assert.Throws<IOException>(() => UnixMarkdownTarget.AnonymousRegularIdentity(file.SafeFileHandle));
        }
        File.Delete(named);

        var bytes = Encoding.UTF8.GetBytes("## synthetic\r\n**raw** 😀");
        using var cancel = new CancellationTokenSource();
        var checkpoints = 0;
        var status = UnixMarkdownCopyPublisher.Publish(managed, outside, "copy.md", bytes,
            () => true, default, () => { Assert.Empty(Directory.GetFileSystemEntries(managed)); checkpoints++; },
            action => action());
        Assert.Equal(WorkspaceDatabaseFiles.TextFilePublicationStatus.Exported, status);
        Assert.Equal(1, checkpoints);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(outside, "copy.md")));
        Assert.Empty(Directory.GetFileSystemEntries(managed));

        var cancelled = UnixMarkdownCopyPublisher.Publish(managed, outside, "cancel.md", bytes,
            () => true, cancel.Token, () => { Assert.Empty(Directory.GetFileSystemEntries(managed)); cancel.Cancel(); },
            action => action());
        Assert.Equal(WorkspaceDatabaseFiles.TextFilePublicationStatus.Cancelled, cancelled);
        Assert.False(File.Exists(Path.Combine(outside, "cancel.md")));
        Assert.Empty(Directory.GetFileSystemEntries(managed));
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenAnonymousProbe(
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path,
        int flags, uint mode);

    private sealed class BlockingReader(IMarkdownEditSnapshotReader inner) : IMarkdownEditSnapshotReader
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<byte[]?> ReadEditBytesAsync(string root, MarkdownDocumentCandidate candidate, CancellationToken token)
        {
            var bytes = await inner.ReadEditBytesAsync(root, candidate, token);
            Entered.TrySetResult();
            await Release.Task.WaitAsync(token);
            return bytes;
        }
    }
    private sealed class TestDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = EditorTestPaths.CreateDirectory("maiksb-edit-snapshot-");
        public string Path => _directory.FullName;
        public void Dispose() => _directory.Delete(recursive: true);
    }

}

internal static class EditorTestPaths
{
    public static DirectoryInfo CreateDirectory(string prefix)
    {
        var created = Directory.CreateTempSubdirectory(prefix).FullName;
        var current = Path.GetPathRoot(created)!;
        foreach (var part in Path.GetRelativePath(current, created).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (new DirectoryInfo(current).ResolveLinkTarget(returnFinalTarget: true) is { } target)
                current = target.FullName;
        }
        if (OperatingSystem.IsWindows())
        {
            var longPath = new StringBuilder(32768);
            var length = GetLongPathNameW(current, longPath, (uint)longPath.Capacity);
            if (length == 0 || length >= longPath.Capacity) throw new IOException("Cannot resolve synthetic fixture path.");
            current = longPath.ToString();
        }
        return new DirectoryInfo(current);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode,
        ExactSpelling = true, SetLastError = true)]
    private static extern uint GetLongPathNameW(string shortPath, StringBuilder longPath, uint size);
}
