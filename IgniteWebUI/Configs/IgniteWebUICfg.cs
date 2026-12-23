using IgniteAPI.Attributes;
using IgniteAPI.Utils;
using YamlDotNet.Serialization;

namespace IgniteWebUI.Configs
{
    public class IgniteWebUICfg : ConfigBase<IgniteWebUICfg>
    {
        [EnvVar("TORCH2_PANEL_NAME")]
        [YamlMember(Description = "Name of the Web UI Panel")]
        public string PanelName { get; set; } = "Torch2 Web UI";

        [EnvVar("TORCH2_WEB_PORT")]
        [YamlMember(Description = "Port of the website. Not used when ASPNETCORE_URLS or --urls sets the addresses")]
        public int Port { get; set; } = 7076;

        [EnvVar("TORCH2_LOGIN_DAYS")]
        [YamlMember(Description = "Days until somebody who doesn't visit the website has to sign in again")]
        public int LoginDays { get; set; } = 7;

        [YamlMember(Description = "Logging Configuration")]
        public LoggingConfig Logging { get; set; } = new LoggingConfig();

        [YamlMember(Description = "Network Configuration")]
        public NetworkConfig Network { get; set; } = new NetworkConfig();

        [YamlMember(Description = "Dark Theme Palette Configuration")]
        public DarkPaletteConfig DarkPalette { get; set; } = new DarkPaletteConfig();

        [YamlMember(Description = "Light Theme Palette Configuration")]
        public LightPaletteConfig LightPalette { get; set; } = new LightPaletteConfig();
    }
}
