using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;

namespace MaiksB.Studio.Tests;

/// <summary>Buffers bounded, path-free first-chance signals for a later Avalonia dispatcher-pump failure.</summary>
internal static class HeadlessDispatcherFirstChanceDiagnostics
{
    private const int RingCapacity = 16;
    private const int MaximumSignals = 8_192;
    private const int MaximumDumps = 4;
    private const int MaximumLatePumpChecks = 64;
    private const int MaximumLatePumpDumps = 4;
    private const int MaximumTypeNameLength = 128;

    private static readonly object StateLock = new();
    private static readonly Observation[] Ring = new Observation[RingCapacity];
    private static int _ringNext;
    private static int _ringCount;
    private static int _signalCount;
    private static int _dumpCount;
    private static int _latePumpCheckCount;
    private static int _latePumpDumpCount;
    private static long _sequence;

    [ThreadStatic]
    private static bool _insideObserver;

    /// <summary>Installs the observer before xUnit starts invoking test cases.</summary>
    [ModuleInitializer]
    internal static void Install() => AppDomain.CurrentDomain.FirstChanceException += Observe;

    private static void Observe(object? sender, FirstChanceExceptionEventArgs args)
    {
        if (_insideObserver)
        {
            return;
        }

        _insideObserver = true;
        try
        {
            var exception = args.Exception;
            bool ringBudgetExhausted;
            lock (StateLock)
            {
                ringBudgetExhausted = _signalCount >= MaximumSignals;
            }
            if (ringBudgetExhausted)
            {
                ObserveLatePumpSignal(exception);
                return;
            }

            var exceptionType = GetBoundedTypeName(exception);
            var isDispatcherPumpSignal = IsDispatcherPumpSignal(exception);
            long observedSequence = 0;
            Observation[]? snapshot = null;
            var dumpNumber = 0;

            lock (StateLock)
            {
                // A concurrent observer might consume the last ring slot while we inspect the stack.
                ringBudgetExhausted = _signalCount >= MaximumSignals;
                if (!ringBudgetExhausted)
                {
                    observedSequence = ++_sequence;
                    _signalCount++;
                    Ring[_ringNext] = new Observation(observedSequence, exceptionType);
                    _ringNext = (_ringNext + 1) % RingCapacity;
                    _ringCount = Math.Min(_ringCount + 1, RingCapacity);

                    if (isDispatcherPumpSignal && _dumpCount < MaximumDumps)
                    {
                        dumpNumber = ++_dumpCount;
                        snapshot = SnapshotThrough(observedSequence);
                    }
                }
            }

            if (ringBudgetExhausted)
            {
                ObserveLatePumpSignal(exception);
                return;
            }
            if (snapshot is not null)
            {
                WriteSnapshot(snapshot, observedSequence, dumpNumber);
            }
        }
        catch
        {
            // The observer must never change exception handling or test results.
        }
        finally
        {
            _insideObserver = false;
        }
    }

    // After the general ring budget, preserve a separate bounded opportunity to observe the
    // exact PlatformNotSupportedException signature seen in the CI dispatcher failures.
    // Do not label the frozen early ring as preceding context for a much later signal.
    private static void ObserveLatePumpSignal(Exception exception)
    {
        if (exception is not PlatformNotSupportedException)
        {
            return;
        }

        int checkNumber;
        lock (StateLock)
        {
            if (_latePumpCheckCount >= MaximumLatePumpChecks || _latePumpDumpCount >= MaximumLatePumpDumps)
            {
                return;
            }
            checkNumber = ++_latePumpCheckCount;
        }

        if (!IsDispatcherPumpSignal(exception))
        {
            return;
        }

        int dumpNumber;
        lock (StateLock)
        {
            if (_latePumpDumpCount >= MaximumLatePumpDumps)
            {
                return;
            }
            dumpNumber = ++_latePumpDumpCount;
        }

        Console.Error.WriteLine(FormattableString.Invariant(
            $"[HEADLESS-FIRST-CHANCE] {DateTimeOffset.UtcNow:O}; category=dispatcher-pump-late; ring-budget=exhausted/{MaximumSignals}; check={checkNumber}/{MaximumLatePumpChecks}; dump={dumpNumber}/{MaximumLatePumpDumps}; records=0; type={GetBoundedTypeName(exception)}"));
    }

    private static string GetBoundedTypeName(Exception exception)
    {
        try
        {
            var typeName = exception.GetType().FullName;
            if (string.IsNullOrEmpty(typeName))
            {
                return "unknown";
            }

            return typeName.Length <= MaximumTypeNameLength
                ? typeName
                : typeName.Substring(0, MaximumTypeNameLength);
        }
        catch
        {
            return "unknown";
        }
    }

    private static bool IsDispatcherPumpSignal(Exception exception)
    {
        try
        {
            var stack = exception.StackTrace;
            return stack is not null &&
                   (stack.Contains("Avalonia.Threading.Dispatcher.PushFrame", StringComparison.Ordinal) ||
                    stack.Contains("Avalonia.Headless.HeadlessUnitTestSession.DispatchCore", StringComparison.Ordinal));
        }
        catch
        {
            return false;
        }
    }

    // The ring is process-wide. Parallel tests can appear together; sequence is observation order,
    // not proof that one exception caused the later dispatcher-pump signal.
    private static Observation[] SnapshotThrough(long finalSequence)
    {
        var firstSequence = Math.Max(1, finalSequence - RingCapacity + 1);
        var snapshot = new Observation[_ringCount];
        var snapshotCount = 0;
        for (var sequence = firstSequence; sequence <= finalSequence; sequence++)
        {
            var observation = Ring[(int)((sequence - 1) % RingCapacity)];
            if (observation.Sequence == sequence)
            {
                snapshot[snapshotCount++] = observation;
            }
        }

        if (snapshotCount == snapshot.Length)
        {
            return snapshot;
        }

        var boundedSnapshot = new Observation[snapshotCount];
        Array.Copy(snapshot, boundedSnapshot, snapshotCount);
        return boundedSnapshot;
    }

    private static void WriteSnapshot(Observation[] snapshot, long signalSequence, int dumpNumber)
    {
        try
        {
            var output = new StringBuilder(1024);
            output.Append("[HEADLESS-FIRST-CHANCE] ")
                .Append(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture))
                .Append("; category=dispatcher-pump; observed-sequence=")
                .Append(signalSequence.ToString(CultureInfo.InvariantCulture))
                .Append('/')
                .Append(MaximumSignals.ToString(CultureInfo.InvariantCulture))
                .Append("; dump=")
                .Append(dumpNumber.ToString(CultureInfo.InvariantCulture))
                .Append('/')
                .Append(MaximumDumps.ToString(CultureInfo.InvariantCulture))
                .Append("; records=")
                .Append(snapshot.Length.ToString(CultureInfo.InvariantCulture));
            foreach (var observation in snapshot)
            {
                output.AppendLine()
                    .Append("[HEADLESS-FIRST-CHANCE] observed-sequence=")
                    .Append(observation.Sequence.ToString(CultureInfo.InvariantCulture))
                    .Append("; type=")
                    .Append(observation.ExceptionType)
                    .AppendLine();
            }

            Console.Error.WriteLine(output.ToString());
        }
        catch
        {
            // Console output is best-effort and is outside the exception path being observed.
        }
    }

    private readonly record struct Observation(long Sequence, string ExceptionType);
}
