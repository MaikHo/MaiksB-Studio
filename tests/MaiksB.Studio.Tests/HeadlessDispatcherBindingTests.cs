using Avalonia;
using Avalonia.Headless;
using Avalonia.ReactiveUI;
using Avalonia.Threading;

namespace MaiksB.Studio.Tests;

/// <summary>Reproduces an invalid pre-platform dispatcher without timing or repeated blind runs.</summary>
[Collection("Avalonia headless")]
public sealed class HeadlessDispatcherBindingTests
{
    [Fact, Trait("Suite", "Headless")]
    public async Task PlatformSetupRebindsOnlyThePrematureFallbackAndActuallyPumpsTheAsyncTest()
    {
        var uncorrected = HeadlessUnitTestSession.StartNew(typeof(UncorrectedProbe));
        try
        {
            // The async action uses no product data or UI calls. It simply makes the
            // upstream session invoke PushFrame; the forced fallback must reproduce the real signature.
            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await Assert.ThrowsAsync<PlatformNotSupportedException>(() =>
                    uncorrected.Dispatch(() => pending.Task, deadline.Token));
            }
            finally { pending.TrySetResult(true); }
        }
        finally
        {
            // The upstream completion source permits inline continuations on its dispatch worker.
            // Dispose joins that worker; always join from a separate thread.
            await Task.Run(uncorrected.Dispose);
        }

        var corrected = HeadlessUnitTestSession.StartNew(typeof(CorrectedProbe));
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Assert.True(await corrected.Dispatch(async () =>
            {
                WorkspaceWindowSmokeTests.SetupHeadless();
                var owner = Dispatcher.UIThread;
                Assert.True(owner.SupportsRunLoops);
                var thread = Environment.CurrentManagedThreadId;
                // Schedule the continuation through the real loop, not a bypassed synchronous test path.
                var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                owner.Post(() => completion.TrySetResult(Environment.CurrentManagedThreadId == thread));
                Assert.True(await completion.Task.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Same(owner, Dispatcher.UIThread);
                HeadlessTestApplication.EnsureControlledDispatcher();
                Assert.Same(owner, Dispatcher.UIThread); // healthy dispatchers are never reset
                return true;
            }, deadline.Token));
        }
        finally { await Task.Run(corrected.Dispose); }
    }

    private static AppBuilder BuildWithPrematureAccess(bool correct)
    {
        var builder = AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
        var initialize = builder.WindowingSubsystemInitializer ?? throw new InvalidOperationException("Headless initializer unavailable.");
        builder.UseWindowingSubsystem(() =>
        {
            // The framework has entered its fresh test scope but not bound the headless loop.
            Assert.False(Dispatcher.UIThread.SupportsRunLoops);
            initialize();
        }, "Headless");
        if (correct) builder.AfterPlatformServicesSetup(_ => HeadlessTestApplication.EnsureControlledDispatcher());
        return builder.UseReactiveUI();
    }

    public sealed class UncorrectedProbe
    {
        public static AppBuilder BuildAvaloniaApp() => BuildWithPrematureAccess(false);
    }

    public sealed class CorrectedProbe
    {
        public static AppBuilder BuildAvaloniaApp() => BuildWithPrematureAccess(true);
    }
}
