namespace IgniteWebUI.Models.DTOs
{
    /// <summary>What came of adding several mods at once.</summary>
    public class AddModsResult
    {
        public int Added { get; set; }

        /// <summary>Mods the list already had.</summary>
        public int Duplicates { get; set; }

        /// <summary>What couldn't be added, with the reason, written for the user.</summary>
        public List<string> Problems { get; set; } = [];
    }
}
