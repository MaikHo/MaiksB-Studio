using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MaiksB.Studio.Persistence;

/// <summary>Atomically publishes a same-volume directory without replacing a destination entry.</summary>
internal static class NoReplaceDirectoryPublisher
{
    private const int AtCurrentWorkingDirectory = -100;
    private const uint RenameNoReplace = 1;
    private const uint RenameExclusive = 4;
    private const int UnixFileExists = 17;
    private const int WindowsFileExists = 80;
    private const int WindowsAlreadyExists = 183;

    /// <returns>False only when a destination entry already exists.</returns>
    internal static bool TryPublish(string stagingPath, string destinationPath)
    {
        bool published;
        int error;
        if (OperatingSystem.IsLinux())
        {
            published = RenameAt2(AtCurrentWorkingDirectory, stagingPath, AtCurrentWorkingDirectory,
                destinationPath, RenameNoReplace) == 0;
            error = published ? 0 : Marshal.GetLastPInvokeError();
            if (!published && error == UnixFileExists) return false;
        }
        else if (OperatingSystem.IsMacOS())
        {
            published = RenameExclusiveMac(stagingPath, destinationPath, RenameExclusive) == 0;
            error = published ? 0 : Marshal.GetLastPInvokeError();
            if (!published && error == UnixFileExists) return false;
        }
        else if (OperatingSystem.IsWindows())
        {
            published = MoveFileWindows(stagingPath, destinationPath);
            error = published ? 0 : Marshal.GetLastPInvokeError();
            if (!published && error is WindowsFileExists or WindowsAlreadyExists) return false;
        }
        else
        {
            throw new PlatformNotSupportedException("Atomic no-replace directory publication is not supported on this platform.");
        }

        if (published) return true;
        throw new IOException("The filesystem could not atomically publish the staged directory without replacement.",
            new Win32Exception(error));
    }

    // Deliberately use runtime marshalling to avoid enabling unsafe code for generated interop.
#pragma warning disable SYSLIB1054
    [DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
    private static extern int RenameAt2(int oldDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string oldPath,
        int newDirectory, [MarshalAs(UnmanagedType.LPUTF8Str)] string newPath, uint flags);

    [DllImport("libc", EntryPoint = "renamex_np", SetLastError = true)]
    private static extern int RenameExclusiveMac([MarshalAs(UnmanagedType.LPUTF8Str)] string oldPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string newPath, uint flags);

    [DllImport("kernel32.dll", EntryPoint = "MoveFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileWindows(string existingFileName, string newFileName);
#pragma warning restore SYSLIB1054
}
