using cxshell.AppManager;
using cxshell.AppManager.Catalog;

namespace cxshell.Tests;

public class AppViewTests
{
    [Theory]
    [InlineData("v1.1.2", "v1.1.2")]    // a release records its tag
    [InlineData("1.4.0", "v1.4.0")]
    [InlineData("2027", "2027")]
    [InlineData("9fb2bc4", "9fb2bc4")]  // a build from source records a commit
    [InlineData("a1b2c3d", "a1b2c3d")]
    [InlineData("", "?")]
    [InlineData(null, "?")]
    public void The_version_is_shown_with_one_v(string? recorded, string shown) =>
        Assert.Equal(shown, new AppView(new CatalogEntry(), AppStatus.Installed, recorded).VersionText);
}
