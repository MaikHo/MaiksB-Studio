using System.Text;
using MaiksB.Studio.Core;
using MaiksB.Studio.Core.Workspaces;
using MaiksB.Studio.Sources;

namespace MaiksB.Studio.Persistence;

/// <summary>Resolves existing workspace markers or safely publishes a new marker for an explicit directory.</summary>
public sealed class WorkspaceIdentityResolver : IWorkspaceIdentityResolver
{
    private const string MarkerName = ".maiksb-workspace-id";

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
            if (File.Exists(marker))
                return new WorkspaceIdentityResolution(root, await ReadIdentityAsync(marker, cancellationToken).ConfigureAwait(false));

            cancellationToken.ThrowIfCancellationRequested();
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
            var value = (await File.ReadAllTextAsync(marker, cancellationToken).ConfigureAwait(false)).Trim();
            return WorkspaceId.Parse(value);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or DecoderFallbackException)
        {
            throw new WorkspaceOpenRejectedException();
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
