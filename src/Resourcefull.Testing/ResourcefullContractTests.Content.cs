using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;

namespace Resourcefull.Testing;

public abstract partial class ResourcefullContractTests
{
    [Fact]
    public async Task UploadAsync_ShouldRoundTripContentAndMetadata_WhenDownloaded()
    {
        // Arrange
        using ServiceProvider provider = BuildServiceProvider();
        IResourceContainerClient container = await NewContainerAsync(provider);
        // Large enough to span several chunks in providers that store content in pieces.
        byte[] payload = RandomNumberGenerator.GetBytes(150_000);
        var options = new ResourceUploadOptions
        {
            Headers = new ResourceHeaders { ContentType = "application/pdf" },
            Metadata = new Dictionary<string, string> { ["author"] = "ada" }
        };

        // Act
        ResourceInfo uploaded = await container.UploadAsync("report.pdf", new MemoryStream(payload), options);
        ResourceContent? content = await container.DownloadContentAsync("report.pdf");

        // Assert
        Assert.Equal(payload, content!.Content.ToArray());
        Assert.Equal("sha256:" + Convert.ToHexStringLower(SHA256.HashData(payload)), uploaded.ContentHash);
        Assert.Equal(uploaded.VersionId, content.ResourceInfo.VersionId);
        Assert.Equal("application/pdf", content.ResourceInfo.ContentType);
        Assert.Equal(payload.Length, content.ResourceInfo.ContentLength);
        Assert.Equal("ada", content.ResourceInfo.Metadata["author"]);
        Assert.True(content.ResourceInfo.IsLatest);
        Assert.Equal(uploaded.ContentHash, content.ResourceInfo.ContentHash);
        ResourceInfo listed = Assert.Single(await container.ListResourcesAsync().ToListAsync());
        Assert.Equal("report.pdf", listed.Name);
        Assert.Equal(uploaded.ContentHash, listed.ContentHash);
        Assert.Equal(uploaded.ContentHash, Assert.Single(await container.GetResourceVersionsAsync("report.pdf")).ContentHash);
    }

    [Fact]
    public async Task UploadAsync_ShouldReturnAndStoreTheMeasuredLength_WhenTheDeclaredLengthIsRightOrAbsent()
    {
        // Arrange
        using ServiceProvider provider = BuildServiceProvider();
        IResourceContainerClient container = await NewContainerAsync(provider);
        byte[] payload = new byte[70_000];
        Random.Shared.NextBytes(payload);

        // Act
        ResourceInfo undeclared = await container.UploadAsync("undeclared.bin", new MemoryStream(payload));
        ResourceInfo declared = await container.UploadAsync("declared.bin", new MemoryStream(payload),
            new ResourceUploadOptions { Headers = new ResourceHeaders
            {
                ContentType = "application/octet-stream",
                ContentLength = payload.Length
            } });
        Exception? wrong = await Record.ExceptionAsync(() => container.UploadAsync("wrong.bin", new MemoryStream(payload),
            new ResourceUploadOptions { Headers = new ResourceHeaders
            {
                ContentType = "application/octet-stream",
                ContentLength = payload.Length + 1
            } }));

        // Assert
        Assert.Equal(payload.Length, undeclared.ContentLength);
        Assert.Equal(payload.Length, (await container.GetResourceInfoAsync("undeclared.bin"))!.ContentLength);
        Assert.Equal(undeclared.ContentHash, declared.ContentHash);
        var mismatch = Assert.IsType<ResourceContentLengthMismatchException>(wrong);
        Assert.Contains("wrong.bin", mismatch.Message);
        Assert.Equal((container.Name, "wrong.bin"), (mismatch.ContainerName, mismatch.ResourceName));
        Assert.False(await container.ExistsAsync("wrong.bin"));
    }

    [Fact]
    public async Task DownloadStreamingAsync_ShouldReturnAReadOnlyForwardOnlyStream_WhenTheResourceExists()
    {
        // Arrange
        using ServiceProvider provider = BuildServiceProvider();
        IResourceContainerClient container = await NewContainerAsync(provider);
        await container.UploadAsync("data.bin", new MemoryStream(new byte[100]));

        // Act
        ResourceDownloadResult? result = await container.DownloadStreamingAsync("data.bin");
        await using Stream stream = result!.Stream;
        int read = await stream.ReadAsync(new byte[10]);

        // Assert
        Assert.True(stream.CanRead);
        Assert.False(stream.CanWrite);
        Assert.False(stream.CanSeek);
        Assert.Equal(100, stream.Length);
        Assert.Equal(read, stream.Position);
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.Position = 0);
        Assert.Throws<NotSupportedException>(() => stream.Write(new byte[1], 0, 1));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(1));
    }

    [Fact]
    public async Task DownloadStreamingAsync_ShouldReadAndDisposeSynchronously_WhenOnASingleThreadedContext()
    {
        // Arrange: several MiB, so a provider that fetches content a page at a time fetches several.
        using ServiceProvider provider = BuildServiceProvider();
        IResourceContainerClient container = await NewContainerAsync(provider);
        byte[] payload = RandomNumberGenerator.GetBytes(3 * 1024 * 1024);
        await container.UploadAsync("report.bin", new MemoryStream(payload));

        // Act: downloaded on the context, as a UI or Blazor Server component would, then read and disposed synchronously
        // there, blocking the only thread that could run anything posted back to it.
        byte[] read = await SingleThreadedContext.RunAsync(async () =>
        {
            using ResourceDownloadResult? download = await container.DownloadStreamingAsync("report.bin");
            using var copy = new MemoryStream();
            byte[] start = new byte[1000];
            download!.Stream.ReadExactly(start);
            copy.Write(start);
            download.Stream.CopyTo(copy);
            return copy.ToArray();
        });

        // Assert
        Assert.Equal(payload, read);
    }

    [Fact]
    public async Task UploadAsync_ShouldStampTheTimeTheVersionBecameCurrent_WhenTheClockMovesOnWhileTheContentIsRead()
    {
        // Arrange: the clock moves on as the content is read, as it would during a large or slow upload.
        var clock = new ManualTimeProvider();
        using ServiceProvider provider = BuildServiceProvider(o => o.Services.AddSingleton<TimeProvider>(clock));
        IResourceContainerClient container = await NewContainerAsync(provider);
        DateTimeOffset readFinished = clock.Now.AddMinutes(5);
        var content = new AdvanceClockOnReadStream(new byte[100], clock, readFinished);

        // Act
        ResourceInfo uploaded = await container.UploadAsync("doc", content);

        // Assert
        Assert.Equal(readFinished, uploaded.LastModified);
        Assert.Equal(readFinished, (await container.GetResourceInfoAsync("doc"))!.LastModified);
    }

    [Fact]
    public async Task UploadAsync_ShouldStoreTheContentFromTheStreamsCurrentPosition_WhenTheStreamHasBeenReadPartway()
    {
        // Arrange: a stream whose 3-byte header the caller has already read past.
        using ServiceProvider provider = BuildServiceProvider();
        IResourceContainerClient container = await NewContainerAsync(provider);
        var content = new MemoryStream([9, 9, 9, 1, 2, 3]) { Position = 3 };

        // Act
        ResourceInfo uploaded = await container.UploadAsync("doc", content);

        // Assert
        Assert.Equal(3, uploaded.ContentLength);
        Assert.Equal([1, 2, 3], (await container.DownloadContentAsync("doc"))!.Content.ToArray());
    }

    [Fact]
    public async Task DownloadContentAsync_ShouldReturnNull_WhenTheResourceDoesNotExist()
    {
        // Arrange
        using ServiceProvider provider = BuildServiceProvider();
        IResourceContainerClient container = await NewContainerAsync(provider);

        // Act
        ResourceContent? content = await container.DownloadContentAsync("missing.txt");

        // Assert
        Assert.Null(content);
        Assert.False(await container.ExistsAsync("missing.txt"));
    }

    /// <summary>Sets <paramref name="clock"/> to <paramref name="readTime"/> when it is first read.</summary>
    private sealed class AdvanceClockOnReadStream(byte[] content, ManualTimeProvider clock, DateTimeOffset readTime) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            clock.Now = readTime;
            return base.ReadAsync(buffer, cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }
}
