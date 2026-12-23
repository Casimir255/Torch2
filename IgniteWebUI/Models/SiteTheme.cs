using IgniteWebUI.Configs;

namespace IgniteWebUI.Models;

/// <summary>A ready-made set of colours for the website, for both dark and light.</summary>
public record SiteTheme(string Name, string Description, DarkPaletteConfig Dark, LightPaletteConfig Light)
{
    public static IReadOnlyList<SiteTheme> All { get; } =
    [
        new("Graphite", "Neutral dark grey with orange", new DarkPaletteConfig
        {
            Background = "#141416", Surface = "#1d1d20", BackgroundGray = "#101012", DrawerBackground = "#18181a", AppbarBackground = "#18181a",
            TextPrimary = "#e4e4e7", TextSecondary = "#a1a1aa", DrawerText = "#a1a1aa", DrawerIcon = "#a1a1aa", AppbarText = "#a1a1aa", ActionDefault = "#a1a1aa",
            GrayLight = "#2a2a2e", GrayLighter = "#1d1d20", LinesDefault = "#303035", TableLines = "#303035", Divider = "#303035", OverlayLight = "#1d1d2080"
        }, new LightPaletteConfig()),
        new("Purple", "Purple-grey with orange", new DarkPaletteConfig(), new LightPaletteConfig()),
        new("Blue", "Deep blue with light blue", new DarkPaletteConfig
        {
            Primary = "#5aa2ff", Background = "#0e1625", Surface = "#162134", BackgroundGray = "#0a111d", DrawerBackground = "#111b2c", AppbarBackground = "#111b2c",
            TextPrimary = "#dce4f0", TextSecondary = "#93a3ba", DrawerText = "#93a3ba", DrawerIcon = "#93a3ba", AppbarText = "#93a3ba", ActionDefault = "#93a3ba",
            GrayLight = "#22304a", GrayLighter = "#162134", LinesDefault = "#263550", TableLines = "#263550", Divider = "#263550", OverlayLight = "#16213480"
        }, new LightPaletteConfig { Primary = "#1967d2" })
    ];

    /// <summary>The theme the website uses now, or null when somebody chose their own colours.</summary>
    public static SiteTheme? Current(IgniteWebUICfg config) =>
        All.FirstOrDefault(t => Same(t.Dark, config.DarkPalette) && Same(t.Light, config.LightPalette));

    private static bool Same<T>(T a, T b) =>
        typeof(T).GetProperties().All(p => string.Equals((string?)p.GetValue(a), (string?)p.GetValue(b), StringComparison.OrdinalIgnoreCase));
}
