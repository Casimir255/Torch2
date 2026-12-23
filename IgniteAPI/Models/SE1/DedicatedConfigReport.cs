namespace IgniteAPI.Models.SE1
{
    /// <summary>The game settings of one profile, as a server sends them to the website.</summary>
    public class DedicatedConfigReport
    {
        public string ProfileName { get; set; } = "";
        public ConfigDedicatedSE1? Config { get; set; }
    }
}
