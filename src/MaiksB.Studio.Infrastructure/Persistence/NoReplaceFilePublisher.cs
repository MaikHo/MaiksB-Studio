using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MaiksB.Studio.Persistence;

/// <summary>Publishes a complete same-volume staging file without replacing a destination entry.</summary>
internal static class NoReplaceFilePublisher
{
    private const int UnixFileExists = 17;
    private const int WindowsFileExists = 80;
    private const int WindowsAlreadyExists = 183;

    /// <summary>Creates a hard link at the destination, returning false only when that name already exists.</summary>
    /// <remarks>The caller must place the staging file beside the destination and remove it after a true result.</remarks>
    internal static bool TryPublish(string stagingPath, string destinationPath)
    {
        bool linked;
        int error;
        if (OperatingSystem.IsWindows())
        {
            linked = CreateHardLinkWindows(destinationPath, stagingPath, IntPtr.Zero);
            error = linked ? 0 : Marshal.GetLastPInvokeError();
            if (!linked && error is WindowsFileExists or WindowsAlreadyExists) return false;
        }
        else if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            linked = LinkUnix(stagingPath, destinationPath) == 0;
            error = linked ? 0 : Marshal.GetLastPInvokeError();
            if (!linked && error == UnixFileExists) return false;
        }
        else
        {
            throw new PlatformNotSupportedException("Atomic no-replace publication is not supported on this platform.");
        }

        if (linked) return true;
        throw new IOException("The filesystem could not atomically publish the staged file without replacement.",
            new Win32Exception(error));
    }

    // Deliberately use runtime marshalling to avoid enabling unsafe code for generated interop.
#pragma warning disable SYSLIB1054
    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkWindows(string newFileName, string existingFileName,
        IntPtr securityAttributes);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int LinkUnix(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string existingPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string newPath);
#pragma warning restore SYSLIB1054
}
