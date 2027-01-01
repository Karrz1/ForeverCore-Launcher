using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>
/// Presents a WebSocket connection as a plain byte stream, the way the Windows launcher's tunnel does:
/// every data frame (text, binary or continuation, FIN ignored) is delivered as bytes in arrival order,
/// writes become single binary frames, pings are answered, a close frame ends the stream.
/// Clients mask their frames, servers do not.
/// </summary>
public sealed class WsStream(Stream inner, bool client) : Stream
{
    public const string HandshakeGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    public const int MaxFrameLength = 16 * 1024 * 1024;

    private const int OpClose = 8;
    private const int OpPing = 9;
    private const int OpPong = 10;
    private const int OpBinary = 2;

    private readonly SemaphoreSlim writeLock = new(1, 1);
    private byte[] pending = [];
    private int pendingAt;
    private bool closed;

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public static string Accept(string key) =>
        Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key.Trim() + HandshakeGuid)));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
    {
        while (pendingAt >= pending.Length)
        {
            if (closed)
                return 0;
            var frame = await ReadFrameAsync(cancel).ConfigureAwait(false);
            if (frame == null)
            {
                closed = true;
                return 0;
            }

            switch (frame.Value.Op)
            {
                case OpClose:
                    closed = true;
                    try
                    {
                        await SendAsync(OpClose, ReadOnlyMemory<byte>.Empty, cancel).ConfigureAwait(false);
                    }
                    catch (Exception e) when (e is IOException or ObjectDisposedException)
                    {
                    }
                    return 0;
                case OpPing:
                    await SendAsync(OpPong, frame.Value.Payload, cancel).ConfigureAwait(false);
                    break;
                case OpPong:
                    break;
                default:
                    pending = frame.Value.Payload;
                    pendingAt = 0;
                    break;
            }
        }

        var count = Math.Min(buffer.Length, pending.Length - pendingAt);
        pending.AsMemory(pendingAt, count).CopyTo(buffer);
        pendingAt += count;
        return count;
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancel = default)
    {
        while (!buffer.IsEmpty)
        {
            var chunk = buffer[..Math.Min(buffer.Length, MaxFrameLength)];
            await SendAsync(OpBinary, chunk, cancel).ConfigureAwait(false);
            buffer = buffer[chunk.Length..];
        }
    }

    public async Task SendCloseAsync(CancellationToken cancel = default)
    {
        try
        {
            await SendAsync(OpClose, ReadOnlyMemory<byte>.Empty, cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }

    private readonly record struct Frame(int Op, byte[] Payload);

    private async Task<Frame?> ReadFrameAsync(CancellationToken cancel)
    {
        var head = new byte[2];
        if (!await FillAsync(head, cancel).ConfigureAwait(false))
            return null;
        var op = head[0] & 0xF;
        var masked = (head[1] & 0x80) != 0;
        long length = head[1] & 0x7F;
        if (length == 126)
        {
            var extended = new byte[2];
            if (!await FillAsync(extended, cancel).ConfigureAwait(false))
                return null;
            length = BinaryPrimitives.ReadUInt16BigEndian(extended);
        }
        else if (length == 127)
        {
            var extended = new byte[8];
            if (!await FillAsync(extended, cancel).ConfigureAwait(false))
                return null;
            length = BinaryPrimitives.ReadInt64BigEndian(extended);
        }
        if (length is < 0 or > MaxFrameLength)
            throw new IOException("WebSocket frame too long");

        var key = new byte[4];
        if (masked && !await FillAsync(key, cancel).ConfigureAwait(false))
            return null;
        var payload = new byte[length];
        if (!await FillAsync(payload, cancel).ConfigureAwait(false))
            return null;
        if (masked)
            Mask(payload, key);
        return new Frame(op, payload);
    }

    private async Task<bool> FillAsync(byte[] buffer, CancellationToken cancel)
    {
        var filled = 0;
        while (filled < buffer.Length)
        {
            int read;
            try
            {
                read = await inner.ReadAsync(buffer.AsMemory(filled), cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                return false;
            }
            if (read <= 0)
                return false;
            filled += read;
        }
        return true;
    }

    private async Task SendAsync(int op, ReadOnlyMemory<byte> data, CancellationToken cancel)
    {
        var key = client ? RandomNumberGenerator.GetBytes(4) : [];
        var frame = BuildFrame(op, data.Span, key);
        await writeLock.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            await inner.WriteAsync(frame, cancel).ConfigureAwait(false);
            await inner.FlushAsync(cancel).ConfigureAwait(false);
        }
        finally
        {
            writeLock.Release();
        }
    }

    /// <summary>A single final frame. A non-empty <paramref name="maskKey"/> (4 bytes) masks the payload as clients must.</summary>
    internal static byte[] BuildFrame(int op, ReadOnlySpan<byte> payload, ReadOnlySpan<byte> maskKey)
    {
        var maskBit = maskKey.IsEmpty ? 0 : 0x80;
        var headerLength = payload.Length < 126 ? 2 : payload.Length < 65536 ? 4 : 10;
        var frame = new byte[headerLength + maskKey.Length + payload.Length];
        frame[0] = (byte)(0x80 | op);
        if (payload.Length < 126)
        {
            frame[1] = (byte)(maskBit | payload.Length);
        }
        else if (payload.Length < 65536)
        {
            frame[1] = (byte)(maskBit | 126);
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2), (ushort)payload.Length);
        }
        else
        {
            frame[1] = (byte)(maskBit | 127);
            BinaryPrimitives.WriteInt64BigEndian(frame.AsSpan(2), payload.Length);
        }

        maskKey.CopyTo(frame.AsSpan(headerLength));
        var body = frame.AsSpan(headerLength + maskKey.Length);
        payload.CopyTo(body);
        if (!maskKey.IsEmpty)
            Mask(body, maskKey);
        return frame;
    }

    private static void Mask(Span<byte> data, ReadOnlySpan<byte> key)
    {
        for (var i = 0; i < data.Length; i++)
            data[i] ^= key[i & 3];
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try
            {
                inner.Dispose();
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
            }
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Reads an HTTP head up to and including the blank line, one byte at a time so no WebSocket byte behind it is consumed.
    /// Null when the stream ends first or the head exceeds <paramref name="max"/> characters.
    /// </summary>
    public static async Task<string?> ReadHeadAsync(Stream stream, int max, CancellationToken cancel = default)
    {
        var head = new StringBuilder();
        var one = new byte[1];
        while (await stream.ReadAsync(one, cancel).ConfigureAwait(false) > 0)
        {
            head.Append((char)one[0]);
            if (one[0] == '\n' && head.Length >= 4 && head[^4] == '\r' && head[^3] == '\n' && head[^2] == '\r')
                return head.ToString();
            if (head.Length > max)
                return null;
        }
        return null;
    }

    public static string? Header(string head, string name)
    {
        var match = Regex.Match(head, "(?im)^" + Regex.Escape(name) + @":\s*(.*?)\s*$");
        return match.Success ? match.Groups[1].Value : null;
    }
}
