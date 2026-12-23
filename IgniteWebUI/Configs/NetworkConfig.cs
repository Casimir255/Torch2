using IgniteAPI.Attributes;
using YamlDotNet.Serialization;

namespace IgniteWebUI.Configs
{
    public class NetworkConfig
    {
        [EnvVar("TORCH2_HTTPS_REDIRECT")]
        [YamlMember(Description = "Enable HTTPS redirection (disable for reverse proxy / Docker setups)")]
        public bool UseHttpsRedirection { get; set; } = true;

        [EnvVar("TORCH2_HTTP_TIMEOUT_SECONDS")]
        [YamlMember(Description = "HTTP client timeout in seconds for panel requests")]
        public int HttpTimeoutSeconds { get; set; } = 5;
    }
}
