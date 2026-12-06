using System.Text;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Core.Sources;
using MaiksB.Studio.Infrastructure.Sources;

namespace MaiksB.Studio.Infrastructure.Workspaces;

/// <summary>Resolves existing workspace markers or safely publishes a new marker for an explicit directory.</summary>
public sealed class WorkspaceIdentityResolver : IWorkspaceIdentityResolver
{
    private const string MarkerName = ".maiksb-workspace-id";
    private const string MarkerLockName = ".maiksb-workspace-id.lock";
    private const int MaximumMarkerBytes = 64;

    /// <inheritdoc />
    public Task<WorkspaceIdentityResolution> ResolveAsync(string selectedRoot, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(selectedRoot);
            cancellationToken.ThrowIfCancellationRequested();
            string root;
            try
            {
                root = Path.GetFullPath(selectedRoot);
                if (!Directory.Exists(root)) throw new WorkspaceOpenRejectedException();
                MarkdownSourceScanner.ValidateExplicitRoot(root);
            }
            catch (WorkspaceOpenRejectedException) { throw; }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                throw new WorkspaceOpenRejectedException();
            }

            var marker = Path.Combine(root, MarkerName);
            if (MarkerEntryExists(root, marker))
                return new WorkspaceIdentityResolution(root, await ReadIdentityAsync(marker, cancellationToken).ConfigureAwait(false));

            cancellationToken.ThrowIfCancellationRequested();
            if (ContainsUnmarkedWorkspaceDatabase(root))
            {
                // A concurrent legitimate opener publishes the marker before initializing its stores.
                // If its store appears during this preflight, wait for the same publication lock and
                // revalidate the marker before deciding that the root is an unmarked legacy workspace.
                var lockPath = Path.Combine(root, MarkerLockName);
                if (!File.Exists(lockPath)) throw new WorkspaceOpenRejectedException();
                await using var preflightLock = await AcquireMarkerLockAsync(root, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (MarkerEntryExists(root, marker))
                    return new WorkspaceIdentityResolution(root, await ReadIdentityAsync(marker, cancellationToken).ConfigureAwait(false));
                throw new WorkspaceOpenRejectedException();
            }

            // Serialize first initialization across processes as well as callers in this process.
            // The lock file is a non-authoritative sidecar; the marker remains the only identity source.
            await using var markerLock = await AcquireMarkerLockAsync(root, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (MarkerEntryExists(root, marker))
                return new WorkspaceIdentityResolution(root, await ReadIdentityAsync(marker, cancellationToken).ConfigureAwait(false));
            if (ContainsUnmarkedWorkspaceDatabase(root)) throw new WorkspaceOpenRejectedException();

            var created = WorkspaceId.Create();
            var temporary = Path.Combine(root, MarkerName + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    bufferSize: 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    var bytes = Encoding.ASCII.GetBytes(created.Value);
                    await file.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                    await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                    file.Flush(flushToDisk: true);
                }
                cancellationToken.ThrowIfCancellationRequested();
                try { File.Move(temporary, marker); }
                catch (IOException) when (File.Exists(marker))
                {
                    return new WorkspaceIdentityResolution(root, await ReadIdentityAsync(marker, cancellationToken).ConfigureAwait(false));
                }
                return new WorkspaceIdentityResolution(root, created);
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (Exception) { /* A leftover uniquely named temp marker is never treated as workspace identity. */ }
            }
        }, cancellationToken);

    private static async Task<WorkspaceId> ReadIdentityAsync(string marker, CancellationToken cancellationToken)
    {
        try
        {
            MarkdownSourceScanner.ValidateExplicitRoot(marker);
            var attributes = File.GetAttributes(marker);
            if (!MarkdownSourceScanner.IsRegularFile(marker, attributes))
                throw new WorkspaceOpenRejectedException();

            await using var stream = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: MaximumMarkerBytes + 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (stream.Length > MaximumMarkerBytes) throw new WorkspaceOpenRejectedException();
            var bytes = new byte[MaximumMarkerBytes + 1];
            var length = 0;
            while (length < bytes.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await stream.ReadAsync(bytes.AsMemory(length, bytes.Length - length), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                length += read;
            }
            if (length > MaximumMarkerBytes) throw new WorkspaceOpenRejectedException();
            var start = length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            var value = new UTF8Encoding(false, true).GetString(bytes, start, length - start).Trim();
            return WorkspaceId.Parse(value);
        }
        catch (WorkspaceOpenRejectedException) { throw; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or DecoderFallbackException)
        {
            throw new WorkspaceOpenRejectedException();
        }
    }

    private static bool MarkerEntryExists(string root, string marker)
    {
        try
        {
            _ = File.GetAttributes(marker);
            return true;
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
        {
            throw new WorkspaceOpenRejectedException();
        }

        // File.GetAttributes may miss a dangling link or race an atomic marker publication.
        // Returning true sends either entry through ReadIdentityAsync, which applies the same
        // no-follow, regular-file, 64-byte, UTF-8, and identity checks as the fast path.
        try
        {
            if (Directory.EnumerateFileSystemEntries(root, "*", SearchOption.TopDirectoryOnly)
                .Any(path => string.Equals(Path.GetFileName(path), MarkerName, StringComparison.Ordinal)))
                return true;
        }
        catch (WorkspaceOpenRejectedException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new WorkspaceOpenRejectedException();
        }
        return false;
    }

    private static async Task<FileStream> AcquireMarkerLockAsync(string root, CancellationToken cancellationToken)
    {
        var lockPath = Path.Combine(root, MarkerLockName);
        var deadline = Environment.TickCount64 + 15_000;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (File.Exists(lockPath) && (File.GetAttributes(lockPath) & FileAttributes.ReparsePoint) != 0)
                    throw new WorkspaceOpenRejectedException();
                var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                    bufferSize: 1, FileOptions.Asynchronous | FileOptions.WriteThrough);
                if ((File.GetAttributes(lockPath) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                {
                    await stream.DisposeAsync().ConfigureAwait(false);
                    throw new WorkspaceOpenRejectedException();
                }
                return stream;
            }
            catch (WorkspaceOpenRejectedException) { throw; }
            catch (IOException) when (Environment.TickCount64 < deadline)
            {
                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException) { throw new WorkspaceOpenRejectedException(); }
        }
    }

    private static bool ContainsUnmarkedWorkspaceDatabase(string root)
    {
        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.TopDirectoryOnly))
        {
            if (!WorkspaceId.TryParse(Path.GetFileName(directory), out _)) continue;
            if (File.Exists(Path.Combine(directory, "workspace.sqlite")) || File.Exists(Path.Combine(directory, "index.sqlite")))
                return true;
        }
        return false;
    }
}
