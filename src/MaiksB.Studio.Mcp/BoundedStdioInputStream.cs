using System.Text;

namespace MaiksB.Studio.Mcp;

/// <summary>Limits one UTF-8 newline-delimited protocol frame before the SDK parses it.</summary>
internal sealed class BoundedStdioInputStream(Stream input, int maximumFrameBytes) : Stream
{
    private static readonly UTF8Encoding s_strictUtf8 = new(false, true);

    private int _currentFrameBytes;
    private Decoder _utf8Decoder = s_strictUtf8.GetDecoder();

    public override bool CanRead => input.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (count == 0)
        {
            if (_currentFrameBytes != 0)
            {
                throw new InvalidDataException("The final MCP frame is missing its newline delimiter.");
            }

            return 0;
        }

        var bytes = buffer.Span[..count];
        var frameStart = 0;
        for (var index = 0; index < bytes.Length; index++)
        {
            if (bytes[index] == (byte)'\n')
            {
                var frameBytes = bytes[frameStart..index];
                CountFrameBytes(frameBytes.Length);
                ValidateUtf8(frameBytes, flush: true);
                _currentFrameBytes = 0;
                _utf8Decoder = s_strictUtf8.GetDecoder();
                frameStart = index + 1;
            }
        }

        var remainingFrameBytes = bytes[frameStart..];
        CountFrameBytes(remainingFrameBytes.Length);
        ValidateUtf8(remainingFrameBytes, flush: false);

        return count;
    }

    private void CountFrameBytes(int count)
    {
        _currentFrameBytes += count;
        if (_currentFrameBytes > maximumFrameBytes)
        {
            throw new InvalidDataException("The MCP input frame exceeded its byte limit.");
        }
    }

    private void ValidateUtf8(ReadOnlySpan<byte> bytes, bool flush)
    {
        try
        {
            Span<char> characters = stackalloc char[1024];
            do
            {
                _utf8Decoder.Convert(bytes, characters, flush, out var bytesUsed, out _, out var completed);
                bytes = bytes[bytesUsed..];
                if (completed)
                {
                    return;
                }
            }
            while (true);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException("The MCP input frame was not valid UTF-8.");
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
        => throw new NotSupportedException("The MCP transport uses asynchronous reads.");

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            input.Dispose();
        }

        base.Dispose(disposing);
    }
}
