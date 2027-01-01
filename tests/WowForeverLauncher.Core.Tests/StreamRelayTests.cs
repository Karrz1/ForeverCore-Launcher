using WowForeverLauncher.Core.Net;

namespace WowForeverLauncher.Core.Tests;

public class StreamRelayTests
{
    /// <summary>The relay sits between <c>A</c> and <c>B</c>; the test talks on <c>ClientEnd</c> (connected to A) and <c>ServerEnd</c> (connected to B).</summary>
    private sealed class Pair
    {
        public Stream A { get; }
        public Stream B { get; }
        public Stream ClientEnd { get; }
        public Stream ServerEnd { get; }

        public Pair()
        {
            (A, ClientEnd) = Connected();
            (B, ServerEnd) = Connected();
        }

        private static (Stream Inside, Stream Outside) Connected()
        {
            var toInside = new MemoryPipe();
            var toOutside = new MemoryPipe();
            return (new DuplexStream(toInside, toOutside), new DuplexStream(toOutside, toInside));
        }
    }

    private sealed class MemoryPipe
    {
        private readonly System.Threading.Channels.Channel<byte[]> _channel = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        private byte[] _pending = [];
        private int _offset;

        public void Write(ReadOnlyMemory<byte> data) => _channel.Writer.TryWrite(data.ToArray());
        public void Complete() => _channel.Writer.TryComplete();

        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel)
        {
            if (_offset >= _pending.Length)
            {
                if (!await _channel.Reader.WaitToReadAsync(cancel))
                    return 0;
                _pending = await _channel.Reader.ReadAsync(cancel);
                _offset = 0;
            }
            int n = Math.Min(buffer.Length, _pending.Length - _offset);
            _pending.AsMemory(_offset, n).CopyTo(buffer);
            _offset += n;
            return n;
        }
    }

    private sealed class DuplexStream(MemoryPipe read, MemoryPipe write) : Stream
    {
        public bool Disposed { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) => read.ReadAsync(buffer, cancel);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => write.Write(buffer.AsMemory(offset, count));
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancel = default)
        {
            if (Disposed)
                throw new ObjectDisposedException(nameof(DuplexStream));
            write.Write(buffer);
            return ValueTask.CompletedTask;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            write.Complete();
            read.Complete();
            base.Dispose(disposing);
        }
    }

    private static async Task<byte[]> ReadExactly(Stream s, int n)
    {
        var buffer = new byte[n];
        await s.ReadExactlyAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        return buffer;
    }

    [Fact]
    public async Task CopiesBothWaysAndClosesWhenOneSideEnds()
    {
        var pair = new Pair();
        var bridge = StreamRelay.BridgeAsync(pair.A, pair.B);

        await pair.ClientEnd.WriteAsync("hello"u8.ToArray());
        Assert.Equal("hello"u8.ToArray(), await ReadExactly(pair.ServerEnd, 5));
        await pair.ServerEnd.WriteAsync("world!"u8.ToArray());
        Assert.Equal("world!"u8.ToArray(), await ReadExactly(pair.ClientEnd, 6));

        await pair.ClientEnd.DisposeAsync();
        await bridge.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(((DuplexStream)pair.A).Disposed);
        Assert.True(((DuplexStream)pair.B).Disposed);
    }

    [Fact]
    public async Task RunsBeforeCloseOnceAndIgnoresItsErrors()
    {
        var pair = new Pair();
        int calls = 0;
        var bridge = StreamRelay.BridgeAsync(pair.A, pair.B, () =>
        {
            calls++;
            throw new IOException("peer gone");
        });
        await pair.ServerEnd.DisposeAsync();
        await bridge.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CancellationEndsTheBridge()
    {
        var pair = new Pair();
        using var cts = new CancellationTokenSource();
        var bridge = StreamRelay.BridgeAsync(pair.A, pair.B, cancel: cts.Token);
        await cts.CancelAsync();
        await bridge.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(((DuplexStream)pair.A).Disposed);
    }
}
