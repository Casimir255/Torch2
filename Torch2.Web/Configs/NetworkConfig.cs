using Torch2.API.Attributes;
using YamlDotNet.Serialization;

namespace Torch2.Web.Configs
{
    public class NetworkConfig
    {
        [EnvVar("TORCH2_HTTPS_REDIRECT")]
        [YamlMember(Description = "Enable HTTPS redirection (disable for reverse proxy / Docker setups)")]
        public bool UseHttpsRedirection { get; set; } = true;

        [EnvVar("TORCH2_HTTPS_PORT")]
        [YamlMember(Description = "Port of the secure address, which opens when a certificate was chosen in the website's settings. Not used when ASPNETCORE_URLS or --urls sets the addresses")]
        public int HttpsPort { get; set; } = 7443;
    }
}
