using SharpConsoleUI;
using SharpConsoleUI.Drivers;
using SharpConsoleUI.Themes;
using cxshell.Settings;

namespace cxshell.Tests;

public class AccentTests
{
    [Theory]
    [InlineData("blue")]
    [InlineData("green")]
    [InlineData("orange")]
    [InlineData("pink")]
    [InlineData("purple")]
    public void AnAccent_ChangesTheHighlights_AndNothingElse(string key)
    {
        var theme = new ModernGrayTheme();
        var result = Accent.Over(theme, key);

        Assert.NotEqual(theme.ActiveBorderForegroundColor, result.ActiveBorderForegroundColor);
        Assert.Equal(theme.Name, result.Name);
        Assert.Equal(theme.WindowBackgroundColor, result.WindowBackgroundColor);
    }

    [Theory]
    [InlineData(Accent.ThemeDefault)]
    [InlineData("no such color")]
    public void WithoutAnAccent_TheThemeIsUsedAsItIs(string key)
    {
        var theme = new ModernGrayTheme();
        Assert.Same(theme, Accent.Over(theme, key));
    }
}
