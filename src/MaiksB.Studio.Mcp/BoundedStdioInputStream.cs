using System.Text;
using System.Text.Json;

namespace MaiksB.Studio.Mcp;

/// <summary>Limits one UTF-8 newline-delimited protocol frame and rejects ambiguous JSON property names before SDK binding.</summary>
internal sealed class BoundedStdioInputStream(Stream input, int maximumFrameBytes) : Stream
{
    private static readonly UTF8Encoding s_strictUtf8 = new(false, true);

    // One extra byte allows the delimiter after a maximum-sized payload.
    private readonly byte[] _pending = new byte[maximumFrameBytes + 1];
    private int _start;
    private int _end;
    private int _validatedEnd;

    public override bool CanRead => input.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty) return 0;
        cancellationToken.ThrowIfCancellationRequested();

        if (_start == _validatedEnd)
        {
            // Validate only the next frame, even if the pipe returned several at once.
            var scan = _start;
            while (true)
            {
                var newline = Array.IndexOf(_pending, (byte)'\n', scan, _end - scan);
                if (newline >= 0)
                {
                    ValidateFrame(_pending.AsMemory(_start, newline - _start));
                    _validatedEnd = newline + 1;
                    break;
                }

                if (_start > 0)
                {
                    _end -= _start;
                    _pending.AsSpan(_start, _end).CopyTo(_pending);
                    _start = _validatedEnd = 0;
                }

                if (_end == _pending.Length)
                {
                    throw new InvalidDataException("The MCP input frame exceeded its byte limit.");
                }

                scan = _end;
                var read = await input.ReadAsync(_pending.AsMemory(_end), cancellationToken).ConfigureAwait(false);
                // A non-cooperative input may have consumed bytes even after cancellation.
                _end += read;
                cancellationToken.ThrowIfCancellationRequested();
                if (read == 0)
                {
                    if (_end == 0) return 0;
                    throw new InvalidDataException("The final MCP frame is missing its newline delimiter.");
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var count = Math.Min(buffer.Length, _validatedEnd - _start);
        _pending.AsMemory(_start, count).CopyTo(buffer);
        _start += count;
        return count;
    }

    private static void ValidateFrame(ReadOnlyMemory<byte> frame)
    {
        ValidateUtf8(frame.Span);
        try
        {
            using var unique = JsonDocument.Parse(frame, new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        catch (JsonException)
        {
            // Preserve the SDK's existing handling of malformed JSON. Both parses use the same syntax
            // and depth rules; the only option differing here is duplicate property-name acceptance.
            try
            {
                using var permissive = JsonDocument.Parse(frame);
            }
            catch (JsonException)
            {
                return;
            }

            // The complete bounded frame is valid JSON but ambiguous. Never pass it to the SDK's
            // dictionary binder, where repeated argument names may already have collapsed to one.
            throw new InvalidDataException("The MCP input frame contained duplicate JSON property names.");
        }
    }

    private static void ValidateUtf8(ReadOnlySpan<byte> bytes)
    {
        try
        {
            _ = s_strictUtf8.GetCharCount(bytes);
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
