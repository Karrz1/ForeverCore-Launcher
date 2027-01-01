using System.IO.Pipelines;
using System.Text;
using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Tunnel;

/// <summary>Two connected in-memory streams: what one side writes the other reads.</summary>
internal sealed class DuplexPair : IAsyncDisposable
{
    public Stream A { get; }
    public Stream B { get; }

    public DuplexPair()
    {
        var aToB = new Pipe();
        var bToA = new Pipe();
        A = new JoinedStream(bToA.Reader.AsStream(), aToB.Writer.AsStream());
        B = new JoinedStream(aToB.Reader.AsStream(), bToA.Writer.AsStream());
    }

    public async ValueTask DisposeAsync()
    {
        await A.DisposeAsync();
        await B.DisposeAsync();
    }

    private sealed class JoinedStream(Stream read, Stream write) : Stream
    {
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => write.Flush();
        public override Task FlushAsync(CancellationToken c) => write.FlushAsync(c);
        public override int Read(byte[] buffer, int offset, int count) => read.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken c = default) => read.ReadAsync(buffer, c);
        public override void Write(byte[] buffer, int offset, int count) => write.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken c = default) => write.WriteAsync(buffer, c);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                read.Dispose();
                write.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

public class WsStreamTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static byte[] Bytes(params int[] values) => values.Select(v => (byte)v).ToArray();

    private static async Task<byte[]> ReadExactly(Stream stream, int count)
    {
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer).AsTask().WaitAsync(Wait);
        return buffer;
    }

    private static WsStream Reading(params byte[] wire) => new(new MemoryStream(wire), client: false);

    [Fact]
    public void Accept_matches_the_RFC_6455_example() =>
        Assert.Equal("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", WsStream.Accept("dGhlIHNhbXBsZSBub25jZQ=="));

    [Fact]
    public void BuildFrame_server_frame_is_unmasked_final_binary()
    {
        var frame = WsStream.BuildFrame(2, "Hello"u8, []);

        Assert.Equal(Bytes(0x82, 0x05, 'H', 'e', 'l', 'l', 'o'), frame);
    }

    [Fact]
    public void BuildFrame_client_frame_is_masked_like_the_RFC_example()
    {
        var frame = WsStream.BuildFrame(1, "Hello"u8, Bytes(0x37, 0xfa, 0x21, 0x3d));

        Assert.Equal(Bytes(0x81, 0x85, 0x37, 0xfa, 0x21, 0x3d, 0x7f, 0x9f, 0x4d, 0x51, 0x58), frame);
    }

    [Theory]
    [InlineData(125, 2)]
    [InlineData(126, 4)]
    [InlineData(65535, 4)]
    [InlineData(65536, 10)]
    public void BuildFrame_picks_the_length_encoding(int length, int headerLength)
    {
        var frame = WsStream.BuildFrame(2, new byte[length], []);

        Assert.Equal(headerLength + length, frame.Length);
        Assert.Equal(headerLength == 2 ? length : headerLength == 4 ? 126 : 127, frame[1]);
        if (headerLength == 4)
            Assert.Equal(length, (frame[2] << 8) | frame[3]);
        if (headerLength == 10)
            Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 1, 0, 0 }, frame[2..10]);
    }

    [Fact]
    public async Task Read_unmasks_a_client_frame()
    {
        await using var ws = Reading(0x81, 0x85, 0x37, 0xfa, 0x21, 0x3d, 0x7f, 0x9f, 0x4d, 0x51, 0x58);

        Assert.Equal("Hello"u8.ToArray(), await ReadExactly(ws, 5));
    }

    [Fact]
    public async Task Read_hands_out_a_large_frame_in_pieces()
    {
        var payload = Enumerable.Range(0, 70000).Select(i => (byte)(i * 31)).ToArray();
        await using var ws = Reading(WsStream.BuildFrame(2, payload, []));
        var buffer = new byte[1000];

        var first = await ws.ReadAsync(buffer);

        Assert.Equal(1000, first);
        Assert.Equal(payload[..1000], buffer);
        Assert.Equal(payload[1000..], await ReadExactly(ws, payload.Length - 1000));
    }

    [Fact]
    public async Task Read_delivers_every_fragment_as_data_in_order()
    {
        // The original ignores FIN and treats continuation frames as data, so fragments arrive as plain bytes.
        var wire = new byte[] { 0x02, 0x03, (byte)'H', (byte)'e', (byte)'l', 0x00, 0x01, (byte)'l', 0x80, 0x01, (byte)'o' };
        await using var ws = Reading(wire);

        Assert.Equal("Hello"u8.ToArray(), await ReadExactly(ws, 5));
        Assert.Equal(0, await ws.ReadAsync(new byte[1]));
    }

    [Fact]
    public async Task Read_skips_empty_frames_and_pongs()
    {
        await using var ws = Reading(0x82, 0x00, 0x8A, 0x02, 1, 2, 0x82, 0x01, 0x42);

        Assert.Equal(Bytes(0x42), await ReadExactly(ws, 1));
    }

    [Fact]
    public async Task Ping_is_answered_with_a_pong_carrying_the_same_payload()
    {
        await using var pair = new DuplexPair();
        await using var server = new WsStream(pair.A, client: false);
        await using var client = new WsStream(pair.B, client: true);

        await pair.B.WriteAsync(WsStream.BuildFrame(9, "hi"u8, Bytes(1, 2, 3, 4)));
        await pair.B.WriteAsync(WsStream.BuildFrame(2, "data"u8, Bytes(9, 9, 9, 9)));

        Assert.Equal("data"u8.ToArray(), await ReadExactly(server, 4));
        var pong = await ReadExactly(pair.B, 4);
        Assert.Equal(Bytes(0x8A, 0x02, 'h', 'i'), pong);
    }

    [Fact]
    public async Task Client_ping_reply_is_masked()
    {
        await using var pair = new DuplexPair();
        await using var client = new WsStream(pair.A, client: true);

        await pair.B.WriteAsync(WsStream.BuildFrame(9, "ab"u8, []));
        await pair.B.WriteAsync(WsStream.BuildFrame(2, "z"u8, []));
        Assert.Equal(Bytes('z'), await ReadExactly(client, 1));

        var reply = await ReadExactly(pair.B, 2 + 4 + 2);
        Assert.Equal(0x8A, reply[0]);
        Assert.Equal(0x80 | 2, reply[1]);
        Assert.Equal("ab"u8.ToArray(), reply[6..].Select((b, i) => (byte)(b ^ reply[2 + (i & 3)])).ToArray());
    }

    [Fact]
    public async Task Close_frame_ends_the_stream_and_is_answered()
    {
        await using var pair = new DuplexPair();
        await using var server = new WsStream(pair.A, client: false);

        await pair.B.WriteAsync(WsStream.BuildFrame(8, [], Bytes(1, 2, 3, 4)));

        Assert.Equal(0, await server.ReadAsync(new byte[8]).AsTask().WaitAsync(Wait));
        Assert.Equal(Bytes(0x88, 0x00), await ReadExactly(pair.B, 2));
        Assert.Equal(0, await server.ReadAsync(new byte[8]));
    }

    [Fact]
    public async Task Read_reports_end_when_the_connection_drops_mid_frame()
    {
        await using var ws = Reading(0x82, 0x05, 1, 2);

        Assert.Equal(0, await ws.ReadAsync(new byte[8]));
    }

    [Fact]
    public async Task Read_refuses_frames_over_16_MiB()
    {
        var head = new byte[] { 0x82, 127, 0, 0, 0, 0, 0x01, 0x00, 0x00, 0x01 };
        await using var ws = Reading(head);

        await Assert.ThrowsAsync<IOException>(async () => _ = await ws.ReadAsync(new byte[1]));
    }

    [Fact]
    public async Task Writes_round_trip_in_both_directions_with_correct_masking()
    {
        await using var pair = new DuplexPair();
        await using var server = new WsStream(pair.A, client: false);
        await using var client = new WsStream(pair.B, client: true);
        var up = Enumerable.Range(0, 100_000).Select(i => (byte)i).ToArray();
        var down = "welcome"u8.ToArray();

        var sending = Task.Run(async () => await client.WriteAsync(up));
        Assert.Equal(up, await ReadExactly(server, up.Length));
        await sending;
        await server.WriteAsync(down);

        Assert.Equal(down, await ReadExactly(client, down.Length));
    }

    [Fact]
    public async Task Empty_write_sends_nothing()
    {
        var sink = new MemoryStream();
        await using var ws = new WsStream(sink, client: true);

        await ws.WriteAsync(ReadOnlyMemory<byte>.Empty);

        Assert.Equal(0, sink.Length);
    }

    [Fact]
    public async Task SendClose_writes_a_close_frame()
    {
        var sink = new MemoryStream();
        await using var ws = new WsStream(sink, client: false);

        await ws.SendCloseAsync();

        Assert.Equal(Bytes(0x88, 0x00), sink.ToArray());
    }

    [Fact]
    public async Task ReadHead_stops_exactly_after_the_blank_line()
    {
        var stream = new MemoryStream("GET / HTTP/1.1\r\nHost: x\r\n\r\nBODY"u8.ToArray());

        var head = await WsStream.ReadHeadAsync(stream, 1000);

        Assert.Equal("GET / HTTP/1.1\r\nHost: x\r\n\r\n", head);
        Assert.Equal('B', stream.ReadByte());
    }

    [Fact]
    public async Task ReadHead_gives_up_on_oversized_or_truncated_heads()
    {
        Assert.Null(await WsStream.ReadHeadAsync(new MemoryStream(Encoding.ASCII.GetBytes(new string('a', 100))), 50));
        Assert.Null(await WsStream.ReadHeadAsync(new MemoryStream("GET / HTTP/1.1\r\n"u8.ToArray()), 1000));
    }

    [Fact]
    public void Header_is_found_case_insensitively_and_trimmed()
    {
        const string head = "HTTP/1.1 101 X\r\nsec-websocket-accept:   abc= \r\nUpgrade: websocket\r\n\r\n";

        Assert.Equal("abc=", WsStream.Header(head, "Sec-WebSocket-Accept"));
        Assert.Equal("websocket", WsStream.Header(head, "Upgrade"));
        Assert.Null(WsStream.Header(head, "Missing"));
    }
}
