namespace IgniteWebUI.Models.Database
{
    /// <summary>A computer that runs the manager and is allowed to connect.</summary>
    public class Machine
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";

        /// <summary>SHA-256 of the machine's key. The key itself is only known to the machine.</summary>
        public string KeyHash { get; set; } = "";

        public DateTime CreatedAt { get; set; }
        public DateTime? LastSeen { get; set; }
    }
}
