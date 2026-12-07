using System.Runtime.CompilerServices;
using MaiksB.Studio.Core.Search;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

[assembly: InternalsVisibleTo("MaiksB.Studio.Tests")]

namespace MaiksB.Studio.Mcp;

/// <summary>Builds the fixed-scope, synthetic-only local research host.</summary>
public static class McpHost
{
    /// <summary>The only protocol revision this research host accepts.</summary>
    public const string ProtocolVersion = "2026-07-28";

    /// <summary>Maximum UTF-8 bytes accepted for a single newline-delimited input frame.</summary>
    public const int MaximumFrameBytes = 16 * 1024;

    /// <summary>Creates the production host with only the fixed synthetic workspace and source.</summary>
    public static ServiceProvider BuildServices()
        => BuildServicesForTesting(Console.OpenStandardInput(), Console.OpenStandardOutput(),
            new SearchDocuments(), new SyntheticSearchIndex());

    /// <summary>Builds the same SDK server around explicit streams and an injected test index.</summary>
    internal static ServiceProvider BuildServicesForTesting(Stream input, Stream output,
        SearchDocuments search, ISearchIndex index)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(index);

        var services = new ServiceCollection();
        services.AddSingleton(search);
        services.AddSingleton<ISearchIndex>(index);
        var searchTool = new SearchDocumentsTool(search, index);
        services.AddSingleton(searchTool);

        services.AddMcpServer(options =>
            {
                options.ProtocolVersion = ProtocolVersion;
                options.ServerInfo = new() { Name = "MaiksB-Studio-Local-Research", Version = "0.1.0" };
            })
            .WithStreamServerTransport(new BoundedStdioInputStream(input, MaximumFrameBytes), output)
            .WithTools([new SearchDocumentsMcpTool(searchTool)]);

        return services.BuildServiceProvider(validateScopes: true);
    }
}
