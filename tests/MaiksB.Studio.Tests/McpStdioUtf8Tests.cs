using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using MaiksB.Studio.Mcp;

namespace MaiksB.Studio.Tests;

public sealed class McpStdioUtf8Tests
{
    [Fact]
    [Trait("Suite", "Integration")]
    public async Task ActualSdkStdioAcceptsValidUnicodeAndRejectsMalformedUtf8()
    {
        var multibyte = await CallHostAsync(Encoding.UTF8.GetBytes("café"));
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

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task BoundedInputStreamHandlesDeterministicUtf8ChunksFrameBoundariesAndByteLimits()
    {
        var expected = Encoding.UTF8.GetBytes("é\n🚀\n");
        Assert.Equal(4, Encoding.UTF8.GetByteCount("🚀"));
        var fragmentedFrames = new ChunkedReadStream(
            [0xC3], [0xA9, 0x0A, 0xF0], [0x9F], [0x9A, 0x80, 0x0A]);
        var accepted = await ReadAllAsync(new BoundedStdioInputStream(fragmentedFrames, 4));
        Assert.Equal(expected, accepted);

        var overLimit = new ChunkedReadStream([0xF0], [0x9F, 0x9A], [0x80, (byte)'a', 0x0A]);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await ReadAllAsync(new BoundedStdioInputStream(overLimit, 4)));
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task OnlyCompleteValidFramesReachTheReaderRegardlessOfChunking()
    {
        foreach (var input in new[]
        {
            new ChunkedReadStream([0xC3, 0xA9, 0x0A, 0xE2, 0x0A]),
            new ChunkedReadStream([0xC3], [0xA9, 0x0A], [0xE2], [0x0A]),
            new ChunkedReadStream([0xC3, 0xA9, 0x0A, 0x61], [0x62]),
        })
        {
            using var stream = new BoundedStdioInputStream(input, 4);
            var buffer = new byte[2];
            Assert.Equal(2, await stream.ReadAsync(buffer));
            Assert.Equal("é", Encoding.UTF8.GetString(buffer));
            Assert.Equal(1, await stream.ReadAsync(buffer));
            Assert.Equal((byte)'\n', buffer[0]);
            await Assert.ThrowsAsync<InvalidDataException>(() => stream.ReadAsync(buffer).AsTask());
        }
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task DuplicateFrameDoesNotLeakAnyBytesAfterAnEarlierValidFrame()
    {
        var valid = Encoding.UTF8.GetBytes("""{"left":{"id":1},"right":{"id":2}}""" + "\n");
        var duplicate = Encoding.UTF8.GetBytes("""{"query":"one","qu\u0065ry":"two"}""" + "\n");
        foreach (var input in new[]
        {
            new ChunkedReadStream([.. valid, .. duplicate]),
            new ChunkedReadStream([.. valid, .. duplicate[..8]], duplicate[8..]),
        })
        {
            using var stream = new BoundedStdioInputStream(input, 128);
            var buffer = new byte[128];
            var count = await stream.ReadAsync(buffer);
            // The first complete frame is usable; identical names in distinct objects are not duplicates.
            Assert.Equal(valid.Length, count);
            Assert.Equal(valid, buffer[..count]);
            Array.Clear(buffer);
            await Assert.ThrowsAsync<InvalidDataException>(() => stream.ReadAsync(buffer).AsTask());
            Assert.Equal(new byte[128], buffer);
            await Assert.ThrowsAsync<InvalidDataException>(() => stream.ReadAsync(buffer).AsTask());
            Assert.Equal(new byte[128], buffer);
        }
    }

    [Theory]
    [Trait("Suite", "Integration")]
    [InlineData("a\né🚀\r\n", 2)]
    [InlineData("a\né🚀\r\n", 1)]
    public async Task CancelledReadPreservesBufferedBytes(string frames, int firstReadSize)
    {
        var bytes = Encoding.UTF8.GetBytes(frames);
        using var input = new MemoryStream(bytes);
        using var stream = new BoundedStdioInputStream(input, 16);
        var first = new byte[firstReadSize];
        Assert.Equal(firstReadSize, await stream.ReadAsync(first));
        Assert.Equal(bytes[..firstReadSize], first);
        Assert.Equal(input.Length, input.Position);

        var cancelled = new CancellationToken(canceled: true);
        Assert.Equal(0, await stream.ReadAsync(Memory<byte>.Empty, cancelled));
        await AssertCancellationPreservesBytesAsync(stream, cancelled, bytes[firstReadSize..]);
    }

    [Fact]
    [Trait("Suite", "Integration")]
    public async Task CancellationDuringReadPreservesBytesReturnedByInput()
    {
        using var cancellation = new CancellationTokenSource();
        var bytes = Encoding.UTF8.GetBytes("é🚀\n");
        using var input = new CancellingInput(bytes, cancellation);
        using var stream = new BoundedStdioInputStream(input, 16);
        await AssertCancellationPreservesBytesAsync(stream, cancellation.Token, bytes);
    }

    private static async Task AssertCancellationPreservesBytesAsync(
        Stream stream, CancellationToken token, byte[] expected)
    {
        var destination = new byte[16];
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.ReadAsync(destination, token).AsTask());
        Assert.Equal(new byte[16], destination);
        Assert.Equal(expected, await ReadAllAsync(stream));
    }

    private sealed class CancellingInput(byte[] bytes, CancellationTokenSource cancellation) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = Read(buffer.Span);
            cancellation.Cancel();
            return ValueTask.FromResult(count);
        }
    }

    private static async Task<HostResult> CallHostAsync(byte[] queryBytes)
    {
        using var process = StartHostProcess();
        try
        {
            await process.StandardInput.BaseStream.WriteAsync(CreateRequest(1, "server/discover", null));
            await process.StandardInput.BaseStream.FlushAsync();
            var discovery = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotNull(discovery);

            await process.StandardInput.BaseStream.WriteAsync(CreateRequest(2, "tools/call", queryBytes));
            await process.StandardInput.BaseStream.FlushAsync();
            var response = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
            process.StandardInput.Close();
            var standardError = await process.StandardError.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            return new(process.ExitCode, response ?? string.Empty, standardError);
        }
        finally
        {
            StopOwnProcess(process);
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using (stream)
        using (var output = new MemoryStream())
        {
            var buffer = new byte[64];
            while (true)
            {
                var count = await stream.ReadAsync(buffer);
                if (count == 0) return output.ToArray();
                output.Write(buffer, 0, count);
            }
        }
    }

    private static void StopOwnProcess(Process process)
    {
        try
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (Exception)
            {
                // A failed assertion must not be replaced by a cleanup exception.
            }

            if (!process.WaitForExit(1000))
            {
                try
                {
                    process.Kill();
                }
                catch (Exception)
                {
                    // The process may exit between the timeout and Kill.
                }

                process.WaitForExit(2000);
            }
        }
        catch (Exception)
        {
            // Cleanup is best-effort and must preserve the original test failure.
        }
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

    private sealed class ChunkedReadStream(params byte[][] chunks) : Stream
    {
        private readonly Queue<byte[]> _chunks = new(chunks);
        private int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_chunks.Count == 0) return ValueTask.FromResult(0);
            var chunk = _chunks.Peek();
            var count = Math.Min(buffer.Length, chunk.Length - _offset);
            chunk.AsMemory(_offset, count).CopyTo(buffer);
            _offset += count;
            if (_offset == chunk.Length)
            {
                _chunks.Dequeue();
                _offset = 0;
            }

            return ValueTask.FromResult(count);
        }

        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException("The bounded stream uses asynchronous reads.");
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
