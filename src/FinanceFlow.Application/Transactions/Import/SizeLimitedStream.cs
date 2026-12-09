namespace FinanceFlow.Application.Transactions.Import;

/// <summary>
/// Reads another stream up to a maximum number of bytes, so an upload is never read past the limit.
/// </summary>
/// <remarks>
/// When the source has more than <c>maxBytes</c>, reading stops (the stream reports its end) and
/// <see cref="LimitExceeded"/> becomes <see langword="true"/>. The source stream is not disposed.
/// </remarks>
internal sealed class SizeLimitedStream(Stream source, long maxBytes) : Stream
{
    private long _bytesRead;

    /// <summary>True once the source turned out to be larger than the limit.</summary>
    public bool LimitExceeded { get; private set; }

    /// <summary>True when at least one byte was read.</summary>
    public bool HasContent => _bytesRead > 0;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer) =>
        LimitExceeded ? 0 : Count(source.Read(buffer[..Allowed(buffer.Length)]));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (LimitExceeded)
        {
            return 0;
        }

        var read = await source.ReadAsync(buffer[..Allowed(buffer.Length)], cancellationToken).ConfigureAwait(false);
        return Count(read);
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    // Asks the source for at most one byte past the limit: enough to know the limit was exceeded.
    private int Allowed(int requested) => (int)Math.Min(requested, maxBytes - _bytesRead + 1);

    private int Count(int read)
    {
        _bytesRead += read;

        if (_bytesRead > maxBytes)
        {
            LimitExceeded = true;
            return 0;
        }

        return read;
    }
}
