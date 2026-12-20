using Heroes.Core.Storage;

namespace Heroes.Core.Tests.Storage;

public class DatabasePathTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("heroes.db")]
    [InlineData("data/heroes.db")]
    [InlineData("./heroes.db")]
    public void R1_4_UnsetOrRelativeSetting_FailsFast(string? configured)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => DatabasePath.Validate(configured));
        Assert.Contains(DatabasePath.SettingName, ex.Message);
    }

    [Fact]
    public void R1_4_AbsolutePathToMissingFile_IsValid()
    {
        var path = Path.Combine(Path.GetTempPath(), "heroes-tests", Guid.NewGuid().ToString("N"), "heroes.db");
        Assert.False(File.Exists(path));
        Assert.Equal(Path.GetFullPath(path), DatabasePath.Validate(path));
    }
}
