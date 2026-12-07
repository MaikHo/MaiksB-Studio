using MaiksB.Studio.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

try
{
    await using var services = McpHost.BuildServices();
    var server = services.GetRequiredService<McpServer>();
    using var shutdown = new CancellationTokenSource();
    ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        shutdown.Cancel();
    };
    Console.CancelKeyPress += cancelHandler;
    try
    {
        await server.RunAsync(shutdown.Token);
    }
    finally
    {
        Console.CancelKeyPress -= cancelHandler;
    }

    return 0;
}
catch (Exception)
{
    // Never put exception text or tool input on stderr; stdout is reserved for MCP frames.
    Console.Error.WriteLine("The local MCP research host stopped safely.");
    return 1;
}
