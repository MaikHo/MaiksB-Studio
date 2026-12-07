using MaiksB.Studio.Core.Search;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace MaiksB.Studio.Mcp;

/// <summary>Builds the fixed-scope, synthetic-only local research host.</summary>
public static class McpHost
{
    /// <summary>The only protocol revision this research host accepts.</summary>
    public const string ProtocolVersion = "2026-07-28";

    /// <summary>Maximum UTF-8 bytes accepted for a single newline-delimited input frame.</summary>
    public const int MaximumFrameBytes = 16 * 1024;

    /// <summary>Creates the host with a synthetic workspace and no persistence or filesystem adapters.</summary>
    public static ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();

        services.AddSingleton<SearchDocuments>();
        services.AddSingleton<SyntheticSearchIndex>();
        services.AddSingleton<ISearchIndex>(provider => provider.GetRequiredService<SyntheticSearchIndex>());
        services.AddMcpServer(options =>
            {
                options.ProtocolVersion = ProtocolVersion;
                options.ServerInfo = new() { Name = "MaiksB-Studio-Local-Research", Version = "0.1.0" };
            })
            .WithStreamServerTransport(
                new BoundedStdioInputStream(Console.OpenStandardInput(), MaximumFrameBytes),
                Console.OpenStandardOutput())
            .WithTools<SearchDocumentsTool>();

        return services.BuildServiceProvider(validateScopes: true);
    }
}
