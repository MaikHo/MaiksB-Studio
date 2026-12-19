using System.Globalization;
using System.Text;
using MaiksB.Studio.Core.Models;
using MaiksB.Studio.Infrastructure.Models;

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    PrintUsage(Console.Out);
    return 0;
}

if (!TryParseOptions(args, out var options) || !Console.IsInputRedirected)
{
    PrintUsage(Console.Error);
    return 2;
}

using var cancellation = new CancellationTokenSource();
ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};
Console.CancelKeyPress += cancelHandler;

try
{
    var input = await ReadBoundedInputAsync(cancellation.Token);
    var profile = new LocalModelProviderProfile(options.Endpoint, options.Timeout);
    using var adapter = new OllamaEmbeddingAdapter(profile);
    var probe = new LocalEmbeddingProbe(adapter);
    var result = await probe.ExecuteAsync(options.ModelId, [input], options.Dimensions, cancellation.Token);

    Console.WriteLine("Local embedding probe succeeded.");
    Console.WriteLine($"Model: {result.ModelId}");
    Console.WriteLine($"Inputs: {result.Vectors.Count}");
    Console.WriteLine($"Dimensions: {result.Dimensions}");
    return 0;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("Local embedding probe cancelled.");
    return 1;
}
catch (EmbeddingProviderException error)
{
    Console.Error.WriteLine($"Local embedding probe failed: {error.Kind}.");
    return 1;
}
catch (ArgumentException)
{
    Console.Error.WriteLine("Invalid model, input, endpoint, or dimension options. Run with --help for usage.");
    return 2;
}
catch (Exception)
{
    Console.Error.WriteLine("Local embedding probe failed unexpectedly.");
    return 1;
}
finally
{
    Console.CancelKeyPress -= cancelHandler;
}

static bool TryParseOptions(string[] arguments, out ProbeOptions options)
{
    string? modelId = null;
    string? endpointValue = "http://127.0.0.1:11434/";
    int? dimensions = null;
    var timeoutSeconds = 30;
    var seen = new HashSet<string>(StringComparer.Ordinal);

    for (var index = 0; index < arguments.Length; index++)
    {
        var key = arguments[index];
        if (key is not ("--model" or "--endpoint" or "--dimensions" or "--timeout-seconds") ||
            !seen.Add(key) || index + 1 >= arguments.Length)
        {
            options = default;
            return false;
        }

        var value = arguments[++index];
        switch (key)
        {
            case "--model":
                modelId = value;
                break;
            case "--endpoint":
                endpointValue = value;
                break;
            case "--dimensions":
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedDimensions))
                {
                    options = default;
                    return false;
                }
                dimensions = parsedDimensions;
                break;
            case "--timeout-seconds":
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out timeoutSeconds) ||
                    timeoutSeconds is < 1 or > 300)
                {
                    options = default;
                    return false;
                }
                break;
        }
    }

    if (string.IsNullOrWhiteSpace(modelId) || !Uri.TryCreate(endpointValue, UriKind.Absolute, out var endpoint))
    {
        options = default;
        return false;
    }

    options = new ProbeOptions(modelId, endpoint, dimensions, TimeSpan.FromSeconds(timeoutSeconds));
    return true;
}

static async Task<string> ReadBoundedInputAsync(CancellationToken cancellationToken)
{
    const int maximumCharacters = 64 * 1024;
    var input = new StringBuilder();
    var buffer = new char[4096];
    while (true)
    {
        var read = await Console.In.ReadAsync(buffer.AsMemory(), cancellationToken);
        if (read == 0) break;
        if (input.Length + read > maximumCharacters)
            throw new ArgumentOutOfRangeException(nameof(input));
        input.Append(buffer, 0, read);
    }

    if (input.Length == 0) throw new ArgumentException("A non-empty input is required.");
    return input.ToString();
}

static void PrintUsage(TextWriter writer)
{
    writer.WriteLine("Usage: echo 'synthetic text' | dotnet run --project src/MaiksB.Studio.EmbeddingProbe -- --model <model-id> [--dimensions <count>] [--endpoint <numeric-loopback-url>] [--timeout-seconds <1-300>]");
    writer.WriteLine("Reads one bounded string from stdin; it does not read files or workspaces.");
}

internal readonly record struct ProbeOptions(string ModelId, Uri Endpoint, int? Dimensions, TimeSpan Timeout);
