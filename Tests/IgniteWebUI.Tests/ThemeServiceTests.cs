using IgniteWebUI.Configs;
using IgniteWebUI.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>
/// Tests for <see cref="ThemeService"/> — MudBlazor theme creation from config,
/// readable text colours, and theme change notification.
/// </summary>
public class ThemeServiceTests
{
    private readonly ITestOutputHelper _output;

    public ThemeServiceTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Verifies that the ThemeService creates a non-null theme on construction.
    /// </summary>
    [Fact]
    public void Constructor_CreatesTheme()
    {
        var config = new IgniteWebUICfg();
        var sut = new ThemeService(config);

        _output.WriteLine($"CurrentTheme is null: {sut.CurrentTheme == null}");

        Assert.NotNull(sut.CurrentTheme);
        Assert.NotNull(sut.CurrentTheme.PaletteDark);
        Assert.NotNull(sut.CurrentTheme.PaletteLight);
    }

    /// <summary>
    /// Verifies that text on buttons and chips stays readable for light and dark colours.
    /// </summary>
    [Theory]
    [InlineData("#ffb545", "#14141c")]
    [InlineData("#3dcb6c", "#14141c")]
    [InlineData("#1976d2", "#ffffff")]
    [InlineData("#000000", "#ffffff")]
    public void TextOn_PicksTheReadableColour(string background, string expected) =>
        Assert.Equal(expected, ThemeService.TextOn(background));

    /// <summary>
    /// Verifies that UpdateTheme replaces the current theme and fires OnThemeChanged.
    /// </summary>
    [Fact]
    public async Task UpdateTheme_FiresOnThemeChanged()
    {
        var sut = new ThemeService(new IgniteWebUICfg());
        var originalTheme = sut.CurrentTheme;

        bool eventFired = false;
        sut.OnThemeChanged += () => { eventFired = true; return Task.CompletedTask; };

        sut.UpdateTheme();

        _output.WriteLine($"Event fired: {eventFired}, Theme replaced: {!ReferenceEquals(originalTheme, sut.CurrentTheme)}");

        Assert.True(eventFired);
        Assert.NotSame(originalTheme, sut.CurrentTheme);
    }

    /// <summary>
    /// Verifies that the theme layout properties include the expected border radius.
    /// </summary>
    [Fact]
    public void Theme_HasExpectedLayoutProperties()
    {
        var sut = new ThemeService(new IgniteWebUICfg());

        _output.WriteLine($"BorderRadius: {sut.CurrentTheme!.LayoutProperties.DefaultBorderRadius}");

        Assert.Equal("6px", sut.CurrentTheme.LayoutProperties.DefaultBorderRadius);
    }
}
