using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using Avalonia.ReactiveUI;
using Avalonia.Threading;

[assembly: AvaloniaTestApplication(typeof(MaiksB.Studio.Tests.HeadlessTestApplication))]

namespace MaiksB.Studio.Tests;

/// <summary>Builds the actual application for each isolated Avalonia headless test.</summary>
public static class HeadlessTestApplication
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions())
        .AfterPlatformServicesSetup(_ => EnsureControlledDispatcher())
        .UseReactiveUI();

    // Avalonia 11.3.9 lazily caches UIThread even before a windowing platform exists.
    // HeadlessUnitTestSession resets the cache *before* platform setup; a premature
    // access in that interval can install a NullDispatcher. SetupUnsafe does not
    // replace it, so PushFrame throws before an asynchronous test can run.
    // Rebind only at this test-only platform-initialized/application-not-created
    // boundary, using the same reset method as the pinned upstream isolation code.
    // A valid controlled dispatcher is never reset, and unsupported or foreign
    // dispatchers after rebind fail rather than skipping any test or assertion.
    internal static void EnsureControlledDispatcher()
    {
        var dispatcher = Dispatcher.UIThread;
        if (!dispatcher.SupportsRunLoops)
        {
            var reset = typeof(Dispatcher).GetMethod("ResetBeforeUnitTests", BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("Avalonia isolated dispatcher reset API changed.");
            reset.Invoke(null, null);
            dispatcher = Dispatcher.UIThread;
        }
        if (!dispatcher.SupportsRunLoops || !dispatcher.CheckAccess())
            throw new InvalidOperationException("Headless platform did not establish a controlled dispatcher on the test thread.");
    }
}
