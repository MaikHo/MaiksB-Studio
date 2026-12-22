using System;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace MaiksB.Studio.Tests;

/// <summary>Emits a small, path-free signal for exceptions raised inside Avalonia's headless dispatcher pump.</summary>
internal static class HeadlessDispatcherFirstChanceDiagnostics
{
    private const int MaximumSignals = 8;
    private static int _signalCount;

    /// <summary>Installs the observer before xUnit starts invoking test cases.</summary>
    [ModuleInitializer]
    internal static void Install() => AppDomain.CurrentDomain.FirstChanceException += Observe;

    private static void Observe(object? sender, FirstChanceExceptionEventArgs args)
    {
        var stack = args.Exception.StackTrace;
        if (stack is null ||
            (!stack.Contains("Avalonia.Threading.Dispatcher.PushFrame", StringComparison.Ordinal) &&
             !stack.Contains("Avalonia.Headless.HeadlessUnitTestSession.DispatchCore", StringComparison.Ordinal)))
        {
            return;
        }

        if (Interlocked.Increment(ref _signalCount) > MaximumSignals)
        {
            return;
        }

        try
        {
            Console.Error.WriteLine(
                "[HEADLESS-FIRST-CHANCE] {0:O}; type={1}; category=dispatcher-pump; signal={2}/{3}",
                DateTimeOffset.UtcNow,
                args.Exception.GetType().FullName ?? "unknown",
                _signalCount,
                MaximumSignals);
        }
        catch
        {
            // Diagnostics must not change exception handling or test outcomes.
        }
    }
}
