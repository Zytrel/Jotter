using Jotter.App;
using Xunit;

public class VersionInfoTests
{
    [Theory]
    [InlineData("1.0.0+0123456789abcdef", "Debug", "1.0.0 (0123456, Debug)")]
    [InlineData("1.0.0+abc", "Release", "1.0.0 (abc, Release)")]
    [InlineData("1.0.0", "Release", "1.0.0 (Release)")]
    [InlineData(null, "Release", "unknown (Release)")]
    public void Formats_version_commit_and_build_type(string? info, string type, string expected)
        => Assert.Equal(expected, VersionInfo.Format(info, type));
}
