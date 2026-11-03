using Childcare.Shared;

namespace Childcare.UnitTests;

public class BuildVersionTests
{
    [Theory]
    [InlineData("0.1.0+125e38c0a1b2c3d4e5f6", "0.1.0 (125e38c)")]
    [InlineData("0.1.0+abc", "0.1.0 (abc)")]
    [InlineData("0.1.0", "0.1.0")]
    [InlineData("0.1.0+", "0.1.0")]
    [InlineData("  1.2.3+0123456789  ", "1.2.3 (0123456)")]
    [InlineData("", "unknown")]
    [InlineData(null, "unknown")]
    public void Format_ShortensTheCommit(string? informationalVersion, string expected)
    {
        Assert.Equal(expected, BuildVersion.Format(informationalVersion));
    }

    [Fact]
    public void Of_ReadsTheMilestoneVersion()
    {
        // Directory.Build.props sets the version every project builds with.
        Assert.StartsWith("0.1.0", BuildVersion.Of(typeof(BuildVersion).Assembly));
    }
}
