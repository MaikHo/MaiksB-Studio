using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using MaiksB.Studio.Core.Models;

namespace MaiksB.Studio.Infrastructure.Models;

internal sealed class LocalModelProviderHttpTransport : IDisposable
{
    internal const int MaxJsonResponseBytes = 1024 * 1024;
    internal const int MaxStreamLineCharacters = 64 * 1024;
    private readonly HttpClient _client;
    private readonly LocalModelProviderProfile _profile;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _clock;

    internal LocalModelProviderHttpTransport(LocalModelProviderProfile profile)
        : this(profile, CreateHandler(profile ?? throw new ArgumentNullException(nameof(profile))))
    {
    }

    internal LocalModelProviderHttpTransport(LocalModelProviderProfile profile, HttpMessageHandler handler, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(handler);
        _profile = profile;
        _timeout = profile.Timeout;
        _clock = clock ?? TimeProvider.System;
        _client = new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = profile.BaseAddress,
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    internal static SocketsHttpHandler CreateHandler(TimeSpan timeout) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        ConnectTimeout = timeout
    };

    internal static SocketsHttpHandler CreateHandler(LocalModelProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var handler = CreateHandler(profile.Timeout);
        if (profile.IsPrivateLan)
            handler.ConnectCallback = (context, token) => ConnectToBoundAddressAsync(profile, context, token);
        return handler;
    }

    internal Operation BeginOperation(CancellationToken cancellationToken) => new(cancellationToken, _timeout, _clock);

    internal async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Operation operation)
    {
        ArgumentNullException.ThrowIfNull(request);
        var requestUri = request.RequestUri;
        if (requestUri is null || requestUri.IsAbsoluteUri ||
            requestUri.OriginalString is not ("api/tags" or "api/show" or "api/chat" or "api/embed" or "api/v1/models" or "api/v1/chat") ||
            !Uri.TryCreate(_client.BaseAddress, requestUri, out var target) ||
            !string.Equals(target.Scheme, _profile.BaseAddress.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(target.GetLeftPart(UriPartial.Authority), _client.BaseAddress!.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase) ||
            !IsAllowedProfileTarget(target) || target.UserInfo.Length != 0 || target.Query.Length != 0 || target.Fragment.Length != 0 ||
            target.AbsolutePath is not ("/api/tags" or "/api/show" or "/api/chat" or "/api/embed" or "/api/v1/models" or "/api/v1/chat"))
            throw new TextModelProviderException(TextModelProviderErrorKind.RequestRejected);
        request.RequestUri = target;
        try
        {
            return await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, operation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (operation.TimedOut)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.TimedOut);
        }
        catch (HttpRequestException)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.ConnectionFailed);
        }
        catch (IOException)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.ConnectionFailed);
        }
    }

    internal static void EnsureSuccess(HttpResponseMessage response, bool modelRequest = false)
    {
        if (response.IsSuccessStatusCode) return;
        throw new TextModelProviderException(modelRequest && response.StatusCode == HttpStatusCode.NotFound
            ? TextModelProviderErrorKind.ModelUnavailable
            : TextModelProviderErrorKind.RequestRejected);
    }

    internal async Task<byte[]> ReadJsonBodyAsync(HttpContent content, Operation operation)
    {
        try
        {
            await using var stream = await content.ReadAsStreamAsync(operation.Token).ConfigureAwait(false);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            while (true)
            {
                var read = await stream.ReadAsync(buffer, operation.Token).ConfigureAwait(false);
                if (read == 0) break;
                if (output.Length + read > MaxJsonResponseBytes)
                    throw new TextModelProviderException(TextModelProviderErrorKind.ResponseLimitExceeded);
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }
        catch (OperationCanceledException) when (operation.TimedOut)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.TimedOut);
        }
        catch (HttpRequestException)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.ConnectionFailed);
        }
        catch (IOException)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.ConnectionFailed);
        }
    }

    internal async ValueTask<string?> ReadLineAsync(BoundedLineReader reader, Operation operation)
    {
        try
        {
            return await reader.ReadLineAsync(operation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (operation.TimedOut)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.TimedOut);
        }
        catch (IOException)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.ConnectionFailed);
        }
        catch (DecoderFallbackException)
        {
            throw new TextModelProviderException(TextModelProviderErrorKind.InvalidResponse);
        }
    }

    internal static HttpRequestMessage CreateGet(string relativePath) => new(HttpMethod.Get, relativePath);

    private bool IsAllowedProfileTarget(Uri target) => _profile.IsPrivateLan
        ? LocalModelProviderProfile.IsExplicitPrivateLan(target)
        : LocalModelProviderProfile.IsExplicitLoopback(target);

    internal static bool IsPermittedConnectTarget(LocalModelProviderProfile profile, DnsEndPoint target) =>
        profile.IsPrivateLan && target.Port == profile.BaseAddress.Port &&
        IPAddress.TryParse(target.Host, out var address) && address.Equals(profile.Address);

    private static async ValueTask<Stream> ConnectToBoundAddressAsync(LocalModelProviderProfile profile,
        SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        if (!IsPermittedConnectTarget(profile, context.DnsEndPoint))
            throw new HttpRequestException("The provider connection target did not match its explicitly configured IP endpoint.");

        var socket = new Socket(profile.Address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(new IPEndPoint(profile.Address, profile.BaseAddress.Port), cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static BoundedLineReader CreateLineReader(Stream stream) => new(stream, MaxStreamLineCharacters);

    internal static HttpRequestMessage CreateJsonPost(string relativePath, object payload, string? accept = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, relativePath)
        {
            Content = new ByteArrayContent(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payload))
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        if (accept is not null) request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        return request;
    }

    public void Dispose() => _client.Dispose();

    internal sealed class Operation : IDisposable
    {
        private readonly CancellationToken _callerToken;
        private readonly TimeProvider _clock;
        private readonly long _started;
        private readonly TimeSpan _timeout;
        private readonly CancellationTokenSource _timeoutSource = new();
        private readonly CancellationTokenSource _linkedSource;

        internal Operation(CancellationToken callerToken, TimeSpan timeout, TimeProvider clock)
        {
            _callerToken = callerToken;
            _clock = clock;
            _started = clock.GetTimestamp();
            _timeout = timeout;
            _linkedSource = CancellationTokenSource.CreateLinkedTokenSource(callerToken, _timeoutSource.Token);
            _timeoutSource.CancelAfter(timeout);
        }

        internal CancellationToken Token => _linkedSource.Token;
        internal bool TimedOut => _timeoutSource.IsCancellationRequested && !_callerToken.IsCancellationRequested;

        // The cancellation timer is cooperative. A consumer can resume after the deadline
        // before the timer callback runs, so terminal classification also checks elapsed time.
        internal void ThrowIfTerminalDeadlineExceeded()
        {
            _callerToken.ThrowIfCancellationRequested();
            if (TimedOut || _clock.GetElapsedTime(_started) >= _timeout)
                throw new TextModelProviderException(TextModelProviderErrorKind.TimedOut);
        }

        public void Dispose()
        {
            _linkedSource.Dispose();
            _timeoutSource.Dispose();
        }
    }

}

internal sealed class BoundedLineReader : IDisposable
{
    private readonly StreamReader _reader;
    private readonly int _maximum;
    private readonly char[] _buffer = new char[4096];
    private int _position;
    private int _length;
    private bool _endOfStream;

    internal BoundedLineReader(Stream stream, int maximum)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _maximum = maximum;
        _reader = new StreamReader(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
            detectEncodingFromByteOrderMarks: false, bufferSize: _buffer.Length, leaveOpen: false);
    }

    internal async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        while (true)
        {
            if (_position == _length)
            {
                if (_endOfStream) return builder.Length == 0 ? null : builder.ToString();
                _length = await _reader.ReadAsync(_buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                _position = 0;
                if (_length == 0)
                {
                    _endOfStream = true;
                    return builder.Length == 0 ? null : builder.ToString();
                }
            }

            var character = _buffer[_position++];
            if (character == '\n')
            {
                if (builder.Length > 0 && builder[^1] == '\r') builder.Length--;
                return builder.ToString();
            }
            builder.Append(character);
            if (builder.Length > _maximum)
                throw new TextModelProviderException(TextModelProviderErrorKind.ResponseLimitExceeded);
        }
    }

    public void Dispose() => _reader.Dispose();
}
