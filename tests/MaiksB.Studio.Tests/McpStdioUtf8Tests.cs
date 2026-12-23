using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Mcp;

namespace MaiksB.Studio.Tests;

public sealed class McpStdioUtf8Tests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ActualSdkStdioAcceptsValidUnicodeAcrossReadsAndRejectsMalformedUtf8()
    {
        var multibyte = await CallHostAsync(Encoding.UTF8.GetBytes("café"), splitMultibyteCharacter: true);
        Assert.True(!string.IsNullOrEmpty(multibyte.Response),
            $"Host exited {multibyte.ExitCode}: {multibyte.StandardError}");
        Assert.Equal(0, multibyte.ExitCode);
        Assert.Equal(string.Empty, multibyte.StandardError);
        using (var response = JsonDocument.Parse(multibyte.Response))
        {
            Assert.False(response.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
        }

        var replacementCharacter = await CallHostAsync(Encoding.UTF8.GetBytes("café\uFFFD"));
        Assert.Equal(0, replacementCharacter.ExitCode);
        using (var response = JsonDocument.Parse(replacementCharacter.Response))
        {
            Assert.True(response.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.Equal("Search query or adapter response was rejected.",
                response.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        }

        foreach (var malformed in new[]
        {
            new byte[] { (byte)'c', (byte)'a', 0xC3, 0x28 },
            new byte[] { (byte)'c', (byte)'a', 0xE2, 0x82 },
        })
        {
            var rejected = await CallHostAsync(malformed);
            Assert.Equal(1, rejected.ExitCode);
            Assert.Equal(string.Empty, rejected.Response);
            Assert.Equal("The local MCP research host stopped safely." + Environment.NewLine,
                rejected.StandardError);
            Assert.DoesNotContain("café", rejected.StandardError, StringComparison.Ordinal);
            Assert.DoesNotContain("\uFFFD", rejected.StandardError, StringComparison.Ordinal);
        }
    }

    private static async Task<HostResult> CallHostAsync(byte[] queryBytes, bool splitMultibyteCharacter = false)
    {
        using var process = StartHostProcess();
        await process.StandardInput.BaseStream.WriteAsync(CreateRequest(1, "server/discover", null));
        await process.StandardInput.BaseStream.FlushAsync();
        var discovery = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(discovery);

        var request = CreateRequest(2, "tools/call", queryBytes);
        if (splitMultibyteCharacter)
        {
            var split = Array.IndexOf(request, (byte)0xC3) + 1;
            Assert.True(split > 0);
            await process.StandardInput.BaseStream.WriteAsync(request.AsMemory(0, split));
            await process.StandardInput.BaseStream.FlushAsync();
            await Task.Delay(50);
            await process.StandardInput.BaseStream.WriteAsync(request.AsMemory(split));
        }
        else
        {
            await process.StandardInput.BaseStream.WriteAsync(request);
        }

        await process.StandardInput.BaseStream.FlushAsync();
        var responseTask = process.StandardOutput.ReadLineAsync();
        var response = await responseTask.WaitAsync(TimeSpan.FromSeconds(10));
        process.StandardInput.Close();
        var standardError = await process.StandardError.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        return new(process.ExitCode, response ?? string.Empty, standardError);
    }

    private static byte[] CreateRequest(int id, string method, byte[]? queryBytes)
    {
        var prefix = Encoding.UTF8.GetBytes($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\",\"params\":");
        if (queryBytes is null)
        {
            return
            [
                .. prefix,
                .. Encoding.UTF8.GetBytes("{\"_meta\":"),
                .. Encoding.UTF8.GetBytes(CreateMetadataJson()),
                .. Encoding.UTF8.GetBytes("}}\n"),
            ];
        }

        return
        [
            .. prefix,
            .. Encoding.UTF8.GetBytes("{\"name\":\"search_documents\",\"arguments\":{\"query\":\""),
            .. queryBytes,
            .. Encoding.UTF8.GetBytes("\",\"limit\":10},\"_meta\":"),
            .. Encoding.UTF8.GetBytes(CreateMetadataJson()),
            .. Encoding.UTF8.GetBytes("}}\n"),
        ];
    }

    private static string CreateMetadataJson()
        => JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["io.modelcontextprotocol/protocolVersion"] = McpHost.ProtocolVersion,
            ["io.modelcontextprotocol/clientInfo"] = new { name = "synthetic-utf8-test", version = "1.0.0" },
            ["io.modelcontextprotocol/clientCapabilities"] = new Dictionary<string, object?>(),
        });

    private static Process StartHostProcess()
    {
        var dotnetHost = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrWhiteSpace(dotnetHost))
        {
            var processPath = Environment.ProcessPath ?? string.Empty;
            dotnetHost = Path.GetFileNameWithoutExtension(processPath)
                .Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                ? processPath
                : Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? string.Empty, "dotnet");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = dotnetHost,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(typeof(McpHost).Assembly.Location);
        return Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start the synthetic MCP host.");
    }

    private sealed record HostResult(int ExitCode, string Response, string StandardError);
}
