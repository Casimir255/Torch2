using IgniteWebUI.Configs;
using IgniteWebUI.Models;
using MudBlazor.Utilities;
using Xunit;

namespace IgniteWebUI.Tests;

public class SiteThemeTests
{
    [Fact]
    public void Current_FindsEveryTheme()
    {
        foreach (var theme in SiteTheme.All)
            Assert.Same(theme, SiteTheme.Current(new IgniteWebUICfg { DarkPalette = theme.Dark, LightPalette = theme.Light }));
    }

    [Fact]
    public void Current_IsNullForOwnColours()
    {
        var config = new IgniteWebUICfg();
        Assert.NotNull(SiteTheme.Current(config));
        config.DarkPalette.Primary = "#123456";
        Assert.Null(SiteTheme.Current(config));
    }

    [Fact]
    public void Text_IsReadableInEveryTheme()
    {
        foreach (var t in SiteTheme.All)
        {
            foreach (var (text, background) in new[]
            {
                (t.Dark.TextPrimary, t.Dark.Background), (t.Dark.TextPrimary, t.Dark.Surface),
                (t.Dark.TextSecondary, t.Dark.Background), (t.Dark.TextSecondary, t.Dark.Surface),
                (t.Light.TextPrimary, t.Light.Surface), (t.Light.TextSecondary, t.Light.Background)
            })
                Assert.True(Contrast(text, background) >= 4.4, $"{t.Name}: {text} on {background} is {Contrast(text, background):0.0}");
        }
    }

    private static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Luminance(string text)
    {
        var color = new MudColor(text);
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

        static double Linear(byte v) => v <= 10 ? v / 3294.6 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
    }
}
