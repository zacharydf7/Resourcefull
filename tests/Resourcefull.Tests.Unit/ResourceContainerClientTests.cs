using Microsoft.Extensions.Logging;
using Moq;
using System.Text;
using Resourcefull.Providers;

namespace Resourcefull.Tests.Unit;

public class ResourceContainerClientTests
{
    private const string Container = "containerName";

    private static ResourceContainerClient NewClient(
        ResourceRepository repository,
        string containerName = Container,
        ResourcefullOptions? options = null,
        IResourceUriProvider? uriProvider = null,
        ILogger? logger = null)
        => new(repository, uriProvider, options ?? new ResourcefullOptions(),
            containerName, logger);

    private static readonly WrittenContent Written = new() { ContentLength = 5, ContentHash = "sha256:written", LastModified = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) };

    private static Mock<ResourceRepository> NewRepository()
    {
        var repository = new Mock<ResourceRepository>();
        repository.Setup(r => r.GetResourceVersionsAsync(It.Is<ResourceAddress>(l => l.ContainerName == Container),
            It.IsAny<CancellationToken>())).ReturnsAsync([]);
        repository.Setup(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(), It.IsAny<Stream>(),
            It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Written);
        return repository;
    }

    public static TheoryData<string?> InvalidResourceNames() =>
    [
        (string?)null,
        "",
        "   ",
        " leading",
        "trailing ",
        new string('a', ResourceNames.MaxResourceNameLength + 1)
    ];

    [Theory]
    [MemberData(nameof(InvalidResourceNames))]
    public async Task EveryResourceNameEntryPoint_ShouldThrowArgumentException_WhenGivenAnInvalidName(string? name)
    {
        // Arrange
        var repository = new Mock<ResourceRepository>(MockBehavior.Strict);
        var client = NewClient(repository.Object, options: new ResourcefullOptions { MaxVersions = 1 });

        // Act & Assert
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.UploadAsync(name!, new MemoryStream()));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.UploadAsync(name!, BinaryData.FromString("x"), new ResourceUploadOptions { Mode = ResourceWriteMode.Replace }));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.RestoreVersionAsync(name!, "v1"));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.DownloadStreamingAsync(name!));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.DownloadContentAsync(name!));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.GetResourceInfoAsync(name!));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.GetResourceVersionsAsync(name!));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.DeleteResourceIfExistsAsync(name!));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.ExistsAsync(name!));
        repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UploadAsync_ShouldStoreTheResource_WhenGivenANameAtTheMaximumLength()
    {
        // Arrange
        var name = new string('a', ResourceNames.MaxResourceNameLength);
        var repository = NewRepository();
        var client = NewClient(repository.Object);

        // Act
        await client.UploadAsync(name, new MemoryStream());

        // Assert
        repository.Verify(r => r.AddResourceAsync(It.Is<NewResourceVersion>(i => i.Resource.ResourceName == name),
            It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UploadAsync_ShouldReturnResourceInfo_WhenNewResourceIsUploaded()
    {
        // Arrange
        var name = "newResourceName";
        var repository = NewRepository();
        var client = NewClient(repository.Object);

        // Act
        ResourceInfo result = await client.UploadAsync(name, new MemoryStream());

        // Assert
        Assert.Equal(Container, result.ContainerName);
        Assert.Equal(name, result.Name);
        repository.Verify(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(),
            It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UploadAsync_ShouldStampUri_WhenUriProviderIsConfigured()
    {
        // Arrange
        var name = "newResourceName";
        var repository = NewRepository();
        var uriProvider = new Mock<IResourceUriProvider>();
        uriProvider.Setup(u => u.GetAbsoluteUri(It.IsAny<ResourceUriContext>()))
            .Returns("http://resources/x");
        var client = NewClient(repository.Object, uriProvider: uriProvider.Object);

        // Act
        ResourceInfo result = await client.UploadAsync(name, new MemoryStream());

        // Assert
        Assert.Equal("http://resources/x", result.Uri);
    }

    private static IResourceUriProvider NewBaseUrlUriProvider()
    {
        var uriProvider = new Mock<IResourceUriProvider>();
        uriProvider.Setup(p => p.GetAbsoluteUri(It.IsAny<ResourceUriContext>())).Returns((ResourceUriContext context)
            => $"https://new.test/{context.ContainerName}/{context.ResourceName}/{context.VersionId}");
        return uriProvider.Object;
    }

    private static ResourceInfo StoredVersion(string versionId) => new()
    {
        ContainerName = Container,
        Name = "report.pdf",
        VersionId = versionId,
        Uri = $"https://old.test/{Container}/report.pdf/{versionId}"
    };

    private static Mock<ResourceRepository> NewRepositoryWithStoredUris()
    {
        var repository = new Mock<ResourceRepository>();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "report.pdf"), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => StoredVersion("v2"));
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, "report.pdf"), "v2", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream());
        repository.Setup(r => r.GetResourcePageAsync(Container, null, null, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => [StoredVersion("v2")]);
        repository.Setup(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, "report.pdf"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => [StoredVersion("v2"), StoredVersion("v1")]);
        return repository;
    }

    [Fact]
    public async Task EveryReadOfAVersion_ShouldReturnTheUriProvidersUri_WhenTheStoredUriIsOutOfDate()
    {
        // Arrange
        var client = NewClient(NewRepositoryWithStoredUris().Object, uriProvider: NewBaseUrlUriProvider());
        string current = $"https://new.test/{Container}/report.pdf/v2";

        // Act & Assert
        Assert.Equal(current, (await client.GetResourceInfoAsync("report.pdf"))!.Uri);
        Assert.Equal(current, (await client.DownloadStreamingAsync("report.pdf"))!.ResourceInfo.Uri);
        Assert.Equal(current, (await client.DownloadContentAsync("report.pdf"))!.ResourceInfo.Uri);
        Assert.Equal([current], (await ((IResourceContainerClient)client).ListResourcesAsync().ToListAsync()).Select(r => r.Uri));
        Assert.Equal([current, $"https://new.test/{Container}/report.pdf/v1"],
            (await client.GetResourceVersionsAsync("report.pdf")).Select(r => r.Uri));
    }

    [Fact]
    public async Task DownloadStreamingAsync_ShouldNotOpenTheStream_WhenTheUriProviderThrows()
    {
        // Arrange
        var repository = NewRepositoryWithStoredUris();
        var uriProvider = new Mock<IResourceUriProvider>();
        uriProvider.Setup(p => p.GetAbsoluteUri(It.IsAny<ResourceUriContext>())).Throws<InvalidOperationException>();
        var client = NewClient(repository.Object, uriProvider: uriProvider.Object);

        // Act
        Task act() => client.DownloadStreamingAsync("report.pdf");

        // Assert: a stream opened here would never reach the caller to be disposed.
        await Assert.ThrowsAsync<InvalidOperationException>(act);
        repository.Verify(r => r.GetResourceStreamAsync(It.IsAny<ResourceAddress>(), It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetResourceInfoAsync_ShouldReturnNoUri_WhenNoUriProviderIsConfigured()
    {
        // Arrange
        var client = NewClient(NewRepositoryWithStoredUris().Object);

        // Act
        ResourceInfo? resourceInfo = await client.GetResourceInfoAsync("report.pdf");

        // Assert
        Assert.Null(resourceInfo!.Uri);
    }

    [Fact]
    public async Task UploadAsync_ShouldUploadResource_WhenContentIsBinaryData()
    {
        // Arrange
        var name = "newResourceName";
        var repository = NewRepository();
        var client = NewClient(repository.Object);

        // Act
        ResourceInfo result = await client.UploadAsync(name, BinaryData.FromString("hello"));

        // Assert
        Assert.Equal(name, result.Name);
        repository.Verify(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(),
            It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UploadAsync_ShouldThrowConflict_WhenResourceExistsAndModeIsCreate()
    {
        // Arrange & Act
        var name = "existingResourceName";
        var repository = NewRepository();
        repository.Setup(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(), It.IsAny<Stream>(),
            It.Is<ResourceWriteCondition?>(c => c != null && c.CreateOnly), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ResourceConflictException("exists"));
        var client = NewClient(repository.Object);

        // Assert
        var exception = await Assert.ThrowsAsync<ResourceConflictException>(
            () => client.UploadAsync(name, new MemoryStream()));
        Assert.Contains(nameof(ResourceWriteMode.Replace), exception.Message);
    }

    [Theory]
    [InlineData(1, ResourceWriteMode.Create, true)]
    [InlineData(1, ResourceWriteMode.Replace, false)]
    [InlineData(10, ResourceWriteMode.Create, true)]
    [InlineData(10, ResourceWriteMode.Replace, false)]
    public async Task UploadAsync_ShouldWriteCreateOnlyOnlyInCreateMode_WhenGivenAModeAndVersionLimit(
        int maxVersions, ResourceWriteMode mode, bool expectedCreateOnly)
    {
        // Arrange
        var repository = NewRepository();
        var client = NewClient(repository.Object, options: new ResourcefullOptions { MaxVersions = maxVersions });

        // Act
        await client.UploadAsync("name", new MemoryStream(), new ResourceUploadOptions { Mode = mode });

        // Assert
        repository.Verify(r => r.AddResourceAsync(It.IsAny<NewResourceVersion>(), It.IsAny<Stream>(),
            It.Is<ResourceWriteCondition?>(c => c!.CreateOnly == expectedCreateOnly), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UploadAsync_ShouldSucceed_WhenResourceExistsAndModeIsReplace()
    {
        // Arrange: the versions as they stand after the write, newest first.
        var name = "existingResourceName";
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, name),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new() { ContainerName = Container, Name = name, VersionId = "new" },
                new() { ContainerName = Container, Name = name, VersionId = "v1" }
            ]);
        var client = NewClient(repository.Object);

        // Act
        ResourceInfo result = await client.UploadAsync(name, new MemoryStream(),
            new ResourceUploadOptions { Mode = ResourceWriteMode.Replace });

        // Assert
        Assert.Equal(name, result.Name);
        repository.Verify(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(),
            It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(r => r.DeleteResourceAsync(new ResourceAddress(Container, name), "v1", It.IsAny<ResourceConditions?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task UploadAsync_ShouldThrowResourceNameException_WhenNameIsBlank(string name)
    {
        // Arrange & Act
        var client = NewClient(new Mock<ResourceRepository>().Object);

        // Assert
        await Assert.ThrowsAsync<ResourceNameException>(
            () => client.UploadAsync(name, new MemoryStream()));
    }

    [Fact]
    public async Task UploadAsync_ShouldThrowArgumentNullException_WhenContentIsNull()
    {
        // Arrange & Act
        var client = NewClient(new Mock<ResourceRepository>().Object);

        // Assert
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => client.UploadAsync("name", (Stream)null!));
    }

    [Fact]
    public async Task UploadAsync_ShouldDeleteOldestVersionAfterStoringTheNewOne_WhenMaxVersionsIsReached()
    {
        // Arrange
        var name = "existingResourceName";
        var versionId = "2025-05-14T12:00:00.0000000Z";
        var calls = new List<string>();
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, name),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new() { ContainerName = Container, Name = name, VersionId = "new" },
                new() { ContainerName = Container, Name = name, VersionId = versionId }
            ]);
        repository.Setup(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(),
            It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("add")).ReturnsAsync(Written);
        repository.Setup(r => r.DeleteResourceAsync(new ResourceAddress(Container, name), versionId, It.IsAny<ResourceConditions?>(),
            It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("delete")).ReturnsAsync(true);
        var options = new ResourcefullOptions { MaxVersions = 1 };
        var client = NewClient(repository.Object, options: options);

        // Act
        await client.UploadAsync(name, new MemoryStream());

        // Assert
        Assert.Equal(["add", "delete"], calls);
    }

    [Fact]
    public async Task UploadAsync_ShouldDeleteEveryExcessVersion_WhenMoreThanMaxVersionsAlreadyExist()
    {
        // Arrange
        var name = "existingResourceName";
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, name),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new() { ContainerName = Container, Name = name, VersionId = "new" },
                new() { ContainerName = Container, Name = name, VersionId = "v3" },
                new() { ContainerName = Container, Name = name, VersionId = "v2" },
                new() { ContainerName = Container, Name = name, VersionId = "v1" }
            ]);
        var options = new ResourcefullOptions { MaxVersions = 2 };
        var client = NewClient(repository.Object, options: options);

        // Act
        await client.UploadAsync(name, new MemoryStream());

        // Assert
        repository.Verify(r => r.DeleteResourceAsync(new ResourceAddress(Container, name), "v1", It.IsAny<ResourceConditions?>(),
            It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(r => r.DeleteResourceAsync(new ResourceAddress(Container, name), "v2", It.IsAny<ResourceConditions?>(),
            It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(r => r.DeleteResourceAsync(new ResourceAddress(Container, name), "v3", It.IsAny<ResourceConditions?>(),
            It.IsAny<CancellationToken>()), Times.Never);
        repository.Verify(r => r.DeleteResourceAsync(new ResourceAddress(Container, name), "new", It.IsAny<ResourceConditions?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UploadAsync_ShouldNotDeleteOldestVersion_WhenMaxVersionsIsNotReached()
    {
        // Arrange
        var name = "existingResourceName";
        var versionId = "2025-05-14T12:00:00.0000000Z";
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, name),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new() { ContainerName = Container, Name = name, VersionId = "new" },
                new() { ContainerName = Container, Name = name, VersionId = versionId }
            ]);
        var options = new ResourcefullOptions { MaxVersions = 2 };
        var client = NewClient(repository.Object, options: options);

        // Act
        await client.UploadAsync(name, new MemoryStream());

        // Assert
        repository.Verify(r => r.DeleteResourceAsync(new ResourceAddress(Container, name), It.IsAny<string>(), It.IsAny<ResourceConditions?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UploadAsync_ShouldNotPrune_WhenTheWriteFails()
    {
        // Arrange
        var name = "existingResourceName";
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, name),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync([new() { ContainerName = Container, Name = name, VersionId = "v1" }]);
        repository.Setup(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(),
            It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        var options = new ResourcefullOptions { MaxVersions = 1 };
        var client = NewClient(repository.Object, options: options);

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.UploadAsync(name, new MemoryStream()));

        // Assert
        repository.Verify(r => r.DeleteResourceAsync(new ResourceAddress(Container, name), It.IsAny<string>(), It.IsAny<ResourceConditions?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DownloadStreamingAsync_ShouldReturnResult_WhenResourceExists()
    {
        // Arrange
        var name = "existingResourceName";
        var stream = new MemoryStream();
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, name), null,
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = name, VersionId = "v1" });
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, name), "v1",
            It.IsAny<CancellationToken>())).ReturnsAsync(stream);
        var client = NewClient(repository.Object);

        // Act
        ResourceDownloadResult? result = await client.DownloadStreamingAsync(name);

        // Assert
        Assert.NotNull(result);
        Assert.Same(stream, result!.Stream);
        Assert.Equal(name, result.ResourceInfo.Name);
    }

    [Fact]
    public async Task DownloadContentAsync_ShouldReturnTheResolvedVersionsContent_WhenCurrentChangesBetweenLookups()
    {
        // Arrange: info resolves "current" to v1, then an upload makes v2 current before the content is read.
        var name = "name";
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, name), null,
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = name, VersionId = "v1" });
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, name), null,
            It.IsAny<CancellationToken>())).ReturnsAsync(new MemoryStream(Encoding.UTF8.GetBytes("v2 content")));
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, name), "v1",
            It.IsAny<CancellationToken>())).ReturnsAsync(new MemoryStream(Encoding.UTF8.GetBytes("v1 content")));
        var client = NewClient(repository.Object);

        // Act
        ResourceContent? content = await client.DownloadContentAsync(name);

        // Assert
        Assert.Equal("v1", content!.ResourceInfo.VersionId);
        Assert.Equal("v1 content", content.Content.ToString());
    }

    [Fact]
    public async Task DownloadStreamingAsync_ShouldReturnNull_WhenResolvedVersionDisappearsBeforeContentIsRead()
    {
        // Arrange: info resolves "current" to v1, then v1 is deleted before its content is read.
        var name = "name";
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, name), null,
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = name, VersionId = "v1" });
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, name), null,
            It.IsAny<CancellationToken>())).ReturnsAsync(new MemoryStream(Encoding.UTF8.GetBytes("v2 content")));
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, name), "v1",
            It.IsAny<CancellationToken>())).ReturnsAsync((Stream?)null);
        var client = NewClient(repository.Object);

        // Act
        ResourceDownloadResult? result = await client.DownloadStreamingAsync(name);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task DownloadStreamingAsync_ShouldReturnNull_WhenResourceDoesNotExist()
    {
        // Arrange
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "missing"), null,
            It.IsAny<CancellationToken>())).ReturnsAsync((ResourceInfo?)null);
        var client = NewClient(repository.Object);

        // Act
        ResourceDownloadResult? result = await client.DownloadStreamingAsync("missing");

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task DownloadContentAsync_ShouldReturnContent_WhenResourceExists()
    {
        // Arrange
        var name = "existingResourceName";
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, name), null,
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = name, VersionId = "v1" });
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, name), "v1",
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MemoryStream(Encoding.UTF8.GetBytes("hello")));
        var client = NewClient(repository.Object);

        // Act
        ResourceContent? content = await client.DownloadContentAsync(name);

        // Assert
        Assert.NotNull(content);
        Assert.Equal("hello", content!.Content.ToString());
    }

    [Fact]
    public async Task DownloadContentAsync_ShouldReturnNull_WhenResourceDoesNotExist()
    {
        // Arrange
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "missing"), null,
            It.IsAny<CancellationToken>())).ReturnsAsync((ResourceInfo?)null);
        var client = NewClient(repository.Object);

        // Act
        ResourceContent? content = await client.DownloadContentAsync("missing");

        // Assert
        Assert.Null(content);
    }

    [Fact]
    public async Task GetResourceInfoAsync_ShouldReturnInfo_WhenExists()
    {
        // Arrange
        var name = "resourceName";
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, name), null,
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = name, VersionId = "v1" });
        var client = NewClient(repository.Object);

        // Act
        ResourceInfo? info = await client.GetResourceInfoAsync(name);

        // Assert
        Assert.Equal(name, info!.Name);
    }

    [Fact]
    public async Task GetResourceInfoAsync_ShouldReturnNull_WhenNotFound()
    {
        // Arrange
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "missing"), null,
            It.IsAny<CancellationToken>())).ReturnsAsync((ResourceInfo?)null);
        var client = NewClient(repository.Object);

        // Act
        ResourceInfo? info = await client.GetResourceInfoAsync("missing");

        // Assert
        Assert.Null(info);
    }

    [Fact]
    public async Task GetResourceVersionsAsync_ShouldReturnAllVersions_WhenMultipleVersionsExist()
    {
        // Arrange
        var name = "resourceName";
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, name),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new() { ContainerName = Container, Name = name, VersionId = "v2", IsLatest = true },
                new() { ContainerName = Container, Name = name, VersionId = "v1" }
            ]);
        var client = NewClient(repository.Object);

        // Act
        IReadOnlyList<ResourceInfo> versions = await client.GetResourceVersionsAsync(name);

        // Assert
        Assert.Equal(2, versions.Count);
        Assert.True(versions[0].IsLatest);
    }

    [Fact]
    public async Task ExistsAsync_ShouldReflectRepository_WhenResourceIsPresentOrMissing()
    {
        // Arrange
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "here"), null,
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = "here", VersionId = "v1" });
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "gone"), null,
            It.IsAny<CancellationToken>())).ReturnsAsync((ResourceInfo?)null);
        var client = NewClient(repository.Object);

        // Act
        bool present = await client.ExistsAsync("here");
        bool missing = await client.ExistsAsync("gone");

        // Assert
        Assert.True(present);
        Assert.False(missing);
    }

    [Fact]
    public async Task DeleteResourceIfExistsAsync_ShouldReturnTrue_WhenRepositoryDeletesTheResource()
    {
        // Arrange
        var repository = NewRepository();
        repository.Setup(r => r.DeleteResourceAsync(new ResourceAddress(Container, "x"), null, It.IsAny<ResourceConditions?>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var client = NewClient(repository.Object);

        // Act
        bool deleted = await client.DeleteResourceIfExistsAsync("x");

        // Assert
        Assert.True(deleted);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public async Task RestoreVersionAsync_ShouldReturnNewVersion_WhenGivenAVersionThatExists(int maxVersions)
    {
        // Arrange
        var name = "resourceName";
        var versionId = "2024-05-14T12:00:00.0000000Z";
        var existing = new ResourceInfo
        {
            ContainerName = Container,
            Name = name,
            VersionId = versionId
        };
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, name), versionId,
            It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        repository.Setup(r => r.CopyResourceAsync(new ResourceAddress(Container, name), versionId, It.IsAny<NewResourceVersion>(),
            It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Written);
        var options = new ResourcefullOptions { MaxVersions = maxVersions };
        var client = NewClient(repository.Object, options: options);

        // Act
        ResourceInfo? result = await client.RestoreVersionAsync(name, versionId);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(name, result!.Name);
        Assert.NotEqual(versionId, result.VersionId);
    }

    [Fact]
    public async Task RestoreVersionAsync_ShouldReturnNull_WhenVersionDoesNotExist()
    {
        // Arrange
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), "v1",
            It.IsAny<CancellationToken>())).ReturnsAsync((ResourceInfo?)null);
        var options = new ResourcefullOptions { MaxVersions = 100 };
        var client = NewClient(repository.Object, options: options);

        // Act
        ResourceInfo? result = await client.RestoreVersionAsync("name", "v1");

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task RestoreVersionAsync_ShouldThrowResourceNameException_WhenTheNameIsBlank()
    {
        // Arrange & Act
        var options = new ResourcefullOptions { MaxVersions = 100 };
        var client = NewClient(new Mock<ResourceRepository>().Object, options: options);

        // Assert
        await Assert.ThrowsAsync<ResourceNameException>(() => client.RestoreVersionAsync("", "v1"));
    }

    [Fact]
    public async Task RestoreVersionAsync_ShouldThrowArgumentException_WhenTheVersionIdIsBlank()
    {
        // Arrange & Act
        var options = new ResourcefullOptions { MaxVersions = 100 };
        var client = NewClient(new Mock<ResourceRepository>().Object, options: options);

        // Assert
        await Assert.ThrowsAsync<ArgumentException>("versionId", () => client.RestoreVersionAsync("name", ""));
    }

    [Fact]
    public async Task UploadAsync_ShouldPassCancellationTokenNone_WhenCalledWithoutAToken()
    {
        // Arrange
        var repository = NewRepository();
        var client = NewClient(repository.Object);

        // Act
        await client.UploadAsync("name", new MemoryStream());

        // Assert
        repository.Verify(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(),
            It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task UploadAsync_ShouldPassTheToken_WhenContentIsAStream()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        var client = NewClient(repository.Object);

        // Act
        await client.UploadAsync("name", new MemoryStream(), null, cts.Token);

        // Assert
        repository.Verify(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(),
            It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), cts.Token), Times.Once);
    }

    [Fact]
    public async Task UploadAsync_ShouldPassTheToken_WhenContentIsBinaryData()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        var client = NewClient(repository.Object);

        // Act
        await client.UploadAsync("name", BinaryData.FromString("hello"), null, cts.Token);

        // Assert
        repository.Verify(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(),
            It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), cts.Token), Times.Once);
    }

    [Fact]
    public async Task RestoreVersionAsync_ShouldPassTheToken_WhenVersionExists()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), "v1", cts.Token))
            .ReturnsAsync(new ResourceInfo
            {
                ContainerName = Container,
                Name = "name",
                VersionId = "v1"
            });
        var client = NewClient(repository.Object,
            options: new ResourcefullOptions { MaxVersions = 100 });

        // Act
        await client.RestoreVersionAsync("name", "v1", cts.Token);

        // Assert
        repository.Verify(r => r.CopyResourceAsync(new ResourceAddress(Container, "name"), "v1", It.IsAny<NewResourceVersion>(),
            It.IsAny<ResourceWriteCondition?>(), cts.Token), Times.Once);
    }

    [Fact]
    public async Task DownloadStreamingAsync_ShouldPassTheToken_WhenResourceExists()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), null, cts.Token))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = "name", VersionId = "v1" });
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, "name"), "v1", cts.Token))
            .ReturnsAsync(new MemoryStream());
        var client = NewClient(repository.Object);

        // Act
        ResourceDownloadResult? result =
            await client.DownloadStreamingAsync("name", cancellationToken: cts.Token);

        // Assert
        Assert.NotNull(result);
        repository.Verify(r => r.GetResourceStreamAsync(new ResourceAddress(Container, "name"), "v1", cts.Token),
            Times.Once);
    }

    [Fact]
    public async Task DownloadContentAsync_ShouldPassTheToken_WhenResourceExists()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), null, cts.Token))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = "name", VersionId = "v1" });
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, "name"), "v1", cts.Token))
            .ReturnsAsync(new MemoryStream());
        var client = NewClient(repository.Object);

        // Act
        ResourceContent? content = await client.DownloadContentAsync("name", null, cts.Token);

        // Assert
        Assert.NotNull(content);
        repository.Verify(r => r.GetResourceStreamAsync(new ResourceAddress(Container, "name"), "v1", cts.Token),
            Times.Once);
    }

    [Fact]
    public async Task DownloadContentAsync_ShouldStopCopyingAndReleaseTheStream_WhenCanceledMidCopy()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var content = new CancelAfterReadsStream(new byte[1024 * 1024], cts, readsBeforeCancel: 1);
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), null, cts.Token))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = "name", VersionId = "v1" });
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, "name"), "v1", cts.Token)).ReturnsAsync(content);
        var client = NewClient(repository.Object);

        // Act
        Task act() => client.DownloadContentAsync("name", null, cts.Token);

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(act);
        Assert.False(content.CanRead);
    }

    [Fact]
    public async Task GetResourceInfoAsync_ShouldPassTheToken_WhenCalledWithOne()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        var client = NewClient(repository.Object);

        // Act
        await client.GetResourceInfoAsync("name", "v1", cts.Token);

        // Assert
        repository.Verify(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), "v1", cts.Token),
            Times.Once);
    }

    [Fact]
    public async Task GetResourceVersionsAsync_ShouldPassTheToken_WhenCalledWithOne()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        var client = NewClient(repository.Object);

        // Act
        await client.GetResourceVersionsAsync("name", cts.Token);

        // Assert
        repository.Verify(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, "name"), cts.Token),
            Times.Once);
    }

    [Fact]
    public async Task DeleteResourceIfExistsAsync_ShouldPassTheToken_WhenCalledWithOne()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        var client = NewClient(repository.Object);

        // Act
        await client.DeleteResourceIfExistsAsync("name", "v1", cancellationToken: cts.Token);

        // Assert
        repository.Verify(r => r.DeleteResourceAsync(new ResourceAddress(Container, "name"), "v1", It.IsAny<ResourceConditions?>(), cts.Token),
            Times.Once);
    }

    [Fact]
    public async Task GetResourcePageAsync_ShouldPassTheToken_WhenCalledWithOne()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.GetResourcePageAsync(Container, null, null, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var client = NewClient(repository.Object);

        // Act
        await client.GetResourcePageAsync(null, null, cts.Token);

        // Assert
        repository.Verify(r => r.GetResourcePageAsync(Container, null, null, It.IsAny<int>(), cts.Token), Times.Once);
    }

    [Fact]
    public async Task ListResourcesAsync_ShouldPassTheToken_WhenEnumeratedWithOne()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.GetResourcePageAsync(Container, null, null, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var client = NewClient(repository.Object);

        // Act
        await foreach (ResourceInfo _ in ((IResourceContainerClient)client).ListResourcesAsync(null, cts.Token)) { }

        // Assert
        repository.Verify(r => r.GetResourcePageAsync(Container, null, null, It.IsAny<int>(), cts.Token), Times.Once);
    }

    [Fact]
    public async Task UploadAsync_ShouldPassTheToken_WhenGivenConditions()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(), It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(Written);
        var client = NewClient(repository.Object);

        // Act
        await client.UploadAsync("name", new MemoryStream([1]), new ResourceUploadOptions { Mode = ResourceWriteMode.Replace, Conditions = new ResourceConditions { IfMatchVersionId = "v1" } },
            cts.Token);

        // Assert
        repository.Verify(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(), It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), cts.Token),
            Times.Once);
    }

    [Fact]
    public async Task DownloadStreamingAsync_ShouldPassTheToken_WhenGivenARange()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = "name", VersionId = "v1", ContentLength = 10 });
        repository.Setup(r => r.GetResourceStreamAsync(new ResourceAddress(Container, "name"), "v1", 2, 3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MemoryStream(new byte[10]));
        var client = NewClient(repository.Object);

        // Act
        await client.DownloadStreamingAsync("name", null, new ResourceRange(2, 3), cts.Token);

        // Assert
        repository.Verify(r => r.GetResourceStreamAsync(new ResourceAddress(Container, "name"), "v1", 2, 3, cts.Token), Times.Once);
    }

    [Fact]
    public async Task DeleteResourceIfExistsAsync_ShouldPassTheToken_WhenGivenConditions()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        var conditions = new ResourceConditions { IfMatchVersionId = "v1" };
        var client = NewClient(repository.Object);

        // Act
        await client.DeleteResourceIfExistsAsync("name", null, conditions, cts.Token);

        // Assert
        repository.Verify(r => r.DeleteResourceAsync(new ResourceAddress(Container, "name"), null, conditions, cts.Token), Times.Once);
    }

    [Fact]
    public async Task CopyResourceAsync_ShouldPassTheToken_WhenCalledWithOne()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = "name", VersionId = "v1" });
        repository.Setup(r => r.CopyResourceAsync(It.IsAny<ResourceAddress>(), "v1", It.IsAny<NewResourceVersion>(),
            It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Written);
        var client = NewClient(repository.Object);

        // Act
        await client.CopyResourceAsync("name", "other", "copy", null, cts.Token);

        // Assert
        repository.Verify(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), null, cts.Token), Times.Once);
        repository.Verify(r => r.CopyResourceAsync(It.IsAny<ResourceAddress>(), "v1", It.IsAny<NewResourceVersion>(),
            It.IsAny<ResourceWriteCondition?>(), cts.Token), Times.Once);
    }

    [Fact]
    public async Task MoveResourceAsync_ShouldPassTheToken_WhenCalledWithOne()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.MoveResourceAsync(It.IsAny<ResourceAddress>(), It.IsAny<ResourceAddress>(),
            It.IsAny<ResourceConditions?>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var client = NewClient(repository.Object);

        // Act
        await client.MoveResourceAsync("name", "other", "moved", null, cts.Token);

        // Assert
        repository.Verify(r => r.MoveResourceAsync(It.IsAny<ResourceAddress>(), It.IsAny<ResourceAddress>(),
            It.IsAny<ResourceConditions?>(), cts.Token), Times.Once);
        repository.Verify(r => r.GetResourceInfoAsync(new ResourceAddress("other", "moved"), null, cts.Token), Times.Once);
    }

    [Fact]
    public async Task SetExpiryAsync_ShouldPassTheToken_WhenCalledWithOne()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.SetupGet(r => r.SupportsExpiry).Returns(true);
        var client = NewClient(repository.Object);

        // Act
        await client.SetExpiryAsync("name", "v1", null, cts.Token);

        // Assert
        repository.Verify(r => r.SetExpiryAsync(new ResourceAddress(Container, "name"), "v1", null, cts.Token), Times.Once);
    }

    [Fact]
    public async Task GetUsageAsync_ShouldPassTheToken_WhenCalledWithOne()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.GetContainerUsageAsync(Container, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContainerUsage { StoredSize = 0, ResourceCount = 0, VersionCount = 0 });
        var client = NewClient(repository.Object);

        // Act
        await client.GetUsageAsync(cts.Token);

        // Assert
        repository.Verify(r => r.GetContainerUsageAsync(Container, cts.Token), Times.Once);
    }

    [Fact]
    public async Task ExistsAsync_ShouldPassTheToken_WhenCalledWithOne()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        var client = NewClient(repository.Object);

        // Act
        await client.ExistsAsync("name", null, cts.Token);

        // Assert
        repository.Verify(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), null, cts.Token),
            Times.Once);
    }

    [Fact]
    public async Task UploadAsync_ShouldAssignADistinctVersion7GuidToEachVersion_WhenCalledRepeatedly()
    {
        // Arrange
        var stored = new List<string?>();
        var repository = NewRepository();
        repository.Setup(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(), It.IsAny<Stream>(), It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>()))
            .Callback<NewResourceVersion, Stream, ResourceWriteCondition?, CancellationToken>((info, _, _, _) => stored.Add(info.VersionId))
            .ReturnsAsync(Written);
        var client = NewClient(repository.Object, options: new ResourcefullOptions { MaxVersions = 100 });

        // Act
        for (var i = 0; i < 50; i++)
        {
            await client.UploadAsync("name", new MemoryStream());
        }

        // Assert
        Assert.Equal(50, stored.Distinct().Count());
        Assert.All(stored, id => Assert.Equal(7, Guid.Parse(id!).Version));
    }

    [Fact]
    public async Task UploadAsync_ShouldReturnTheStoredVersionAndStillPrune_WhenCanceledAfterTheWrite()
    {
        // Arrange: overwrite without versioning; the caller cancels as soon as the new version is stored.
        using var cts = new CancellationTokenSource();
        var repository = NewRepository();
        repository.Setup(r => r.AddResourceAsync( It.IsAny<NewResourceVersion>(), It.IsAny<Stream>(),
            It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>()))
            .Callback(cts.Cancel)
            .ReturnsAsync(Written);
        repository.Setup(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, "name"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new() { ContainerName = Container, Name = "name", VersionId = "new" },
                new() { ContainerName = Container, Name = "name", VersionId = "old" }
            ]);
        var client = NewClient(repository.Object);

        // Act
        ResourceInfo result = await client.UploadAsync("name", new MemoryStream(), new ResourceUploadOptions { Mode = ResourceWriteMode.Replace }, cts.Token);

        // Assert
        Assert.Equal("name", result.Name);
        repository.Verify(r => r.DeleteResourceAsync(new ResourceAddress(Container, "name"), "old", It.IsAny<ResourceConditions?>(), CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task UploadAsync_ShouldReturnTheStoredVersionAndLogAWarning_WhenPruningFails()
    {
        // Arrange
        var failure = new InvalidOperationException("storage unavailable");
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, "name"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new() { ContainerName = Container, Name = "name", VersionId = "new" },
                new() { ContainerName = Container, Name = "name", VersionId = "old" }
            ]);
        repository.Setup(r => r.DeleteResourceAsync(new ResourceAddress(Container, "name"), "old", It.IsAny<ResourceConditions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(failure);
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var client = NewClient(repository.Object, logger: logger.Object);

        // Act
        ResourceInfo result = await client.UploadAsync("name", new MemoryStream(), new ResourceUploadOptions { Mode = ResourceWriteMode.Replace });

        // Assert
        Assert.Equal("name", result.Name);
        logger.Verify(l => l.Log(LogLevel.Warning, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), failure,
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Theory]
    [InlineData(5, 5, true)]
    [InlineData(5, 7, true)]
    [InlineData(5, 0, false)]
    [InlineData(5, 2, false)]
    [InlineData(0, 0, false)]
    public async Task UploadAsync_ShouldWarnOnlyWhenTheStreamIsAtItsEnd_WhenGivenAStreamPosition(int length, int position, bool warns)
    {
        // Arrange
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var client = NewClient(NewRepository().Object, logger: logger.Object);
        var content = new MemoryStream(new byte[length]) { Position = position };

        // Act
        await client.UploadAsync("name", content);

        // Assert
        logger.Verify(l => l.Log(LogLevel.Warning, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Exactly(warns ? 1 : 0));
    }

    [Fact]
    public async Task UploadAsync_ShouldStoreTheVersion_WhenLoggingTheStreamAtItsEndThrows()
    {
        // Arrange
        var repository = NewRepository();
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        logger.Setup(l => l.Log(It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>())).Throws(new AggregateException("logger unavailable"));
        var client = NewClient(repository.Object, logger: logger.Object);

        // Act
        ResourceInfo result = await client.UploadAsync("name", new MemoryStream(new byte[5]) { Position = 5 });

        // Assert
        Assert.Equal("name", result.Name);
    }

    [Fact]
    public async Task UploadAsync_ShouldReturnTheStoredVersion_WhenLoggingAPruneFailureThrows()
    {
        // Arrange
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceVersionsAsync(new ResourceAddress(Container, "name"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new() { ContainerName = Container, Name = "name", VersionId = "new" },
                new() { ContainerName = Container, Name = "name", VersionId = "old" }
            ]);
        repository.Setup(r => r.DeleteResourceAsync(new ResourceAddress(Container, "name"), "old", It.IsAny<ResourceConditions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("storage unavailable"));
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        logger.Setup(l => l.Log(It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>())).Throws(new AggregateException("logger unavailable"));
        var client = NewClient(repository.Object, logger: logger.Object);

        // Act
        ResourceInfo result = await client.UploadAsync("name", new MemoryStream(), new ResourceUploadOptions { Mode = ResourceWriteMode.Replace });

        // Assert
        Assert.Equal("name", result.Name);
    }

    [Fact]
    public async Task UploadAsync_ShouldReturnWhatWasStored_WhenTheWriteSucceeds()
    {
        // Arrange: the caller declares nothing about the length and keeps its own metadata dictionary.
        var metadata = new Dictionary<string, string> { ["k"] = "v" };
        var client = NewClient(NewRepository().Object);

        // Act
        ResourceInfo result = await client.UploadAsync("name", new MemoryStream(), new ResourceUploadOptions { Metadata = metadata });

        // Assert
        Assert.Equal(Written.ContentLength, result.ContentLength);
        Assert.Equal(Written.ContentHash, result.ContentHash);
        Assert.Equal(Written.LastModified, result.LastModified);
        Assert.True(result.IsLatest);
        Assert.NotSame(metadata, result.Metadata);
        Assert.Equal(metadata, result.Metadata);
    }

    [Fact]
    public async Task RestoreVersionAsync_ShouldMeasureTheRestoredContent_WhenTheStoredLengthIsWrong()
    {
        // Arrange: an older version whose stored length came from a caller and is wrong.
        var repository = NewRepository();
        repository.Setup(r => r.GetResourceInfoAsync(new ResourceAddress(Container, "name"), "v1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ResourceInfo { ContainerName = Container, Name = "name", VersionId = "v1", ContentLength = 999 });
        long? declaredLength = -1;
        repository.Setup(r => r.CopyResourceAsync(new ResourceAddress(Container, "name"), "v1", It.IsAny<NewResourceVersion>(),
                It.IsAny<ResourceWriteCondition?>(), It.IsAny<CancellationToken>()))
            .Callback<ResourceAddress, string?, NewResourceVersion, ResourceWriteCondition?, CancellationToken>(
                (_, _, info, _, _) => declaredLength = info.DeclaredLength)
            .ReturnsAsync(Written);
        var client = NewClient(repository.Object, options: new ResourcefullOptions { MaxVersions = 10 });

        // Act
        ResourceInfo? restored = await client.RestoreVersionAsync("name", "v1");

        // Assert
        Assert.Null(declaredLength);
        Assert.Equal(Written.ContentLength, restored!.ContentLength);
        Assert.True(restored.IsLatest);
    }
}
