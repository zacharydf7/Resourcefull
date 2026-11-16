namespace Resourcefull.EntityFramework;

/// <summary>
/// A version's content, fetched a page of chunks at a time as the caller reads, so only one page is held at once.
/// </summary>
/// <param name="nextPage">Fetches the next chunks' data in index order, with the token of the read that needs them;
/// empty once the content is exhausted. A page's data need only stay valid until the next page is fetched.</param>
/// <param name="length">The content's full length.</param>
/// <param name="owner">What the pages are read through, such as the database context; disposed with the stream.</param>
/// <param name="pagesStart">Where in the content the first page's data starts.</param>
/// <param name="start">Where the stream starts; the data before it, from <paramref name="pagesStart"/>, is skipped.</param>
/// <param name="end">
/// Where the content read must reach, the content's end when null; a read that ends before it throws, as the content
/// was cut short. The stream may go on past it to the end of the last page.
/// </param>
internal class ResourceStream(Func<CancellationToken, Task<IReadOnlyList<ReadOnlyMemory<byte>>>> nextPage, long length,
    IAsyncDisposable? owner = null, long pagesStart = 0, long start = 0, long? end = null) : Stream
{
    private IReadOnlyList<ReadOnlyMemory<byte>> _page = [];
    private int _pageIndex = 0;
    private bool _exhausted = false;
    private ReadOnlyMemory<byte> _currentChunkData = ReadOnlyMemory<byte>.Empty;
    private int _currentChunkPosition = 0;
    private long _position = start;
    private long _skip = start - pagesStart;
    private readonly long _end = end ?? length;

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        while (NeedsPage()) await FetchPageAsync(cancellationToken).ConfigureAwait(false);
        return Copy(buffer.Span);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        // Fetched on the thread pool, since the provider's code beneath may resume on the caller's synchronization
        // context or task scheduler, and a single-threaded one can't run it while Read blocks its only thread.
        while (NeedsPage()) Task.Run(() => FetchPageAsync(CancellationToken.None)).GetAwaiter().GetResult();
        return Copy(buffer);
    }

    /// <summary>
    /// Moves to the next chunk with data left to read. Returns true when the page runs out first and the next page must
    /// be fetched, or false when there's data to copy or no page is left.
    /// </summary>
    private bool NeedsPage()
    {
        while (_currentChunkPosition >= _currentChunkData.Length)
        {
            if (_pageIndex >= _page.Count) return !_exhausted;
            _currentChunkData = _page[_pageIndex++];
            _currentChunkPosition = (int)Math.Min(_skip, _currentChunkData.Length);
            _skip -= _currentChunkPosition;
        }
        return false;
    }

    private async Task FetchPageAsync(CancellationToken cancellationToken)
    {
        _page = await nextPage(cancellationToken).ConfigureAwait(false);
        _pageIndex = 0;
        _exhausted = _page.Count == 0;
    }

    /// <summary>Copies from the current chunk, or returns 0 at the content's end.</summary>
    private int Copy(Span<byte> destination)
    {
        if (_currentChunkPosition >= _currentChunkData.Length)
        {
            if (_position < _end)
                throw new IOException($"The content ended after {_position} of its {length} bytes; it may have been deleted while it was read.");
            return 0;
        }

        var bytesToCopy = Math.Min(destination.Length, _currentChunkData.Length - _currentChunkPosition);

        _currentChunkData.Span.Slice(_currentChunkPosition, bytesToCopy).CopyTo(destination);

        _currentChunkPosition += bytesToCopy;
        _position += bytesToCopy;

        return bytesToCopy;
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => length;

    public override long Position
    {
        get => _position;
        set
        {
            throw new NotSupportedException();
        }
    }

    public override void Flush()
    {
        // Nothing to do here as we're not writing to the stream
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }

    protected override void Dispose(bool disposing)
    {
        // On the thread pool, for the reason Read fetches pages there.
        if (disposing && owner is not null) Task.Run(() => ReleaseAsync().AsTask()).GetAwaiter().GetResult();
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await ReleaseAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    private async ValueTask ReleaseAsync()
    {
        if (owner != null) await owner.DisposeAsync().ConfigureAwait(false);
        owner = null;
    }
}
