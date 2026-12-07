namespace MaiksB.Studio.Mcp;

/// <summary>Limits one UTF-8 newline-delimited protocol frame before the SDK parses it.</summary>
internal sealed class BoundedStdioInputStream(Stream input, int maximumFrameBytes) : Stream
{
    private int _currentFrameBytes;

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
        foreach (var value in bytes)
        {
            if (value == (byte)'\n')
            {
                _currentFrameBytes = 0;
                continue;
            }

            if (++_currentFrameBytes > maximumFrameBytes)
            {
                throw new InvalidDataException("The MCP input frame exceeded its byte limit.");
            }
        }

        return count;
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
