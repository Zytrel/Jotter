using Jotter.Core;
using Xunit;

public class AudioFolderTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("C:\\Some\\Folder", true)]
    public void IsSet_is_false_for_empty_values(string? folder, bool expected) => Assert.Equal(expected, AudioFolder.IsSet(folder));

    [Fact]
    public void IsUsable_requires_an_existing_folder()
    {
        Assert.False(AudioFolder.IsUsable(""));
        Assert.False(AudioFolder.IsUsable(null));
        Assert.False(AudioFolder.IsUsable(Path.Combine(Path.GetTempPath(), "jotter-does-not-exist-" + Guid.NewGuid())));
        Assert.True(AudioFolder.IsUsable(Path.GetTempPath()));
    }
}
