using MudBlazor;
using MudBlazor.Utilities;
using IgniteWebUI.Configs;

namespace IgniteWebUI.Services
{
    public class ThemeService
    {
        private readonly IgniteWebUICfg _config;

        public MudTheme? CurrentTheme { get; private set; }

        public event Func<Task>? OnThemeChanged;

        public ThemeService(IgniteWebUICfg config)
        {
            _config = config;
            CreateTheme();
        }

        public void CreateTheme()
        {
            CurrentTheme = new MudTheme()
            {
                PaletteLight = CreatePaletteLightFromConfig(_config.LightPalette),
                PaletteDark = CreatePaletteDarkFromConfig(_config.DarkPalette),
                LayoutProperties = new LayoutProperties()
                {
                    DefaultBorderRadius = "6px"
                },
                Typography = new Typography()
                {
                    Button = new ButtonTypography() { TextTransform = "none", LetterSpacing = "normal" }
                }
            };
        }

        public void UpdateTheme()
        {
            CreateTheme();

            if (OnThemeChanged != null)
            {
                foreach (Func<Task> handler in OnThemeChanged.GetInvocationList())
                {
                    _ = handler();
                }
            }
        }

        /// <summary>Dark or white text, whichever is easier to read on the colour.</summary>
        internal static string TextOn(string background)
        {
            var color = new MudColor(background);
            var luminance = 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
            return luminance > 0.18 ? "#14141c" : "#ffffff";

            static double Linear(byte value) => value <= 10 ? value / 3294.6 : Math.Pow((value / 255.0 + 0.055) / 1.055, 2.4);
        }

        private PaletteDark CreatePaletteDarkFromConfig(DarkPaletteConfig config)
        {
            return new PaletteDark()
            {
                Primary = config.Primary,
                PrimaryContrastText = TextOn(config.Primary),

                // Pages use this colour for text that matters less. MudBlazor's own is pink, which looks like an error.
                Secondary = config.TextSecondary,
                SecondaryContrastText = TextOn(config.TextSecondary),
                Surface = config.Surface,
                Background = config.Background,
                BackgroundGray = config.BackgroundGray,
                AppbarText = config.AppbarText,
                AppbarBackground = config.AppbarBackground,
                DrawerBackground = config.DrawerBackground,
                ActionDefault = config.ActionDefault,
                ActionDisabled = config.ActionDisabled,
                ActionDisabledBackground = config.ActionDisabledBackground,
                TextPrimary = config.TextPrimary,
                TextSecondary = config.TextSecondary,
                TextDisabled = config.TextDisabled,
                DrawerIcon = config.DrawerIcon,
                DrawerText = config.DrawerText,
                GrayLight = config.GrayLight,
                GrayLighter = config.GrayLighter,
                Info = config.Info,
                InfoContrastText = TextOn(config.Info),
                Success = config.Success,
                SuccessContrastText = TextOn(config.Success),
                Warning = config.Warning,
                WarningContrastText = TextOn(config.Warning),
                Error = config.Error,
                ErrorContrastText = TextOn(config.Error),
                LinesDefault = config.LinesDefault,
                TableLines = config.TableLines,
                Divider = config.Divider,
                OverlayLight = config.OverlayLight
            };
        }

        private PaletteLight CreatePaletteLightFromConfig(LightPaletteConfig config)
        {
            return new PaletteLight()
            {
                Black = config.Black,
                Primary = config.Primary,
                PrimaryContrastText = TextOn(config.Primary),

                // Pages use this colour for text that matters less. MudBlazor's own is pink, which looks like an error.
                Secondary = config.TextSecondary,
                SecondaryContrastText = TextOn(config.TextSecondary),
                Surface = config.Surface,
                Background = config.Background,
                BackgroundGray = config.BackgroundGray,
                AppbarText = config.AppbarText,
                AppbarBackground = config.AppbarBackground,
                DrawerBackground = config.DrawerBackground,
                ActionDefault = config.ActionDefault,
                ActionDisabled = config.ActionDisabled,
                ActionDisabledBackground = config.ActionDisabledBackground,
                TextPrimary = config.TextPrimary,
                TextSecondary = config.TextSecondary,
                TextDisabled = config.TextDisabled,
                DrawerIcon = config.DrawerIcon,
                DrawerText = config.DrawerText,
                GrayLight = config.GrayLight,
                GrayLighter = config.GrayLighter,
                Info = config.Info,
                InfoContrastText = TextOn(config.Info),
                Success = config.Success,
                SuccessContrastText = TextOn(config.Success),
                Warning = config.Warning,
                WarningContrastText = TextOn(config.Warning),
                Error = config.Error,
                ErrorContrastText = TextOn(config.Error),
                LinesDefault = config.LinesDefault,
                TableLines = config.TableLines,
                Divider = config.Divider,
                OverlayLight = config.OverlayLight
            };
        }
    }
}
