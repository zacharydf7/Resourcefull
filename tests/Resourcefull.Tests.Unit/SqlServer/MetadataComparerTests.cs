using Resourcefull.EntityFramework;

namespace Resourcefull.Tests.Unit.SqlServer;

public class MetadataComparerTests
{
    private readonly MetadataComparer _comparer = new();

    [Fact]
    public void Equals_ShouldBeTrueWithTheSameHashCode_WhenGivenTheSameEntriesInAnotherOrder()
    {
        // Arrange
        IDictionary<string, string> first = new Dictionary<string, string> { ["author"] = "ada", ["env"] = "prod" };
        IDictionary<string, string> second = new Dictionary<string, string> { ["env"] = "prod", ["author"] = "ada" };

        // Act
        bool equal = _comparer.Equals(first, second);

        // Assert
        Assert.True(equal);
        Assert.Equal(_comparer.GetHashCode(first), _comparer.GetHashCode(second));
    }

    [Theory]
    [InlineData("author", "grace")]
    [InlineData("editor", "ada")]
    public void Equals_ShouldBeFalse_WhenGivenAChangedOrAddedEntry(string key, string value)
    {
        // Arrange
        IDictionary<string, string> original = new Dictionary<string, string> { ["author"] = "ada" };
        IDictionary<string, string> changed = new Dictionary<string, string>(original) { [key] = value };

        // Act
        bool equal = _comparer.Equals(original, changed);

        // Assert
        Assert.False(equal);
    }

    [Fact]
    public void Snapshot_ShouldCopyTheEntries_WhenGivenMetadata()
    {
        // Arrange
        IDictionary<string, string> metadata = new Dictionary<string, string> { ["author"] = "ada" };

        // Act
        IDictionary<string, string>? snapshot = _comparer.Snapshot(metadata);
        metadata["author"] = "grace";

        // Assert: the snapshot keeps the entries as they were, so the change is detected.
        Assert.Equal("ada", snapshot!["author"]);
        Assert.False(_comparer.Equals(metadata, snapshot));
    }
}
