namespace IgniteWebUI.Models.Database
{
    /// <summary>A role as it is stored. Lists of ids are separated by commas.</summary>
    public class RoleRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Color { get; set; } = "";
        public int Position { get; set; }
        public bool IsEveryone { get; set; }
        public bool OnAllServers { get; set; }
        public string Servers { get; set; } = "";
        public string Permissions { get; set; } = "";
    }

    public class RoleExceptionRow
    {
        public int RoleId { get; set; }
        public string ServerId { get; set; } = "";
        public string Allow { get; set; } = "";
        public string Deny { get; set; } = "";
    }

    public class UserRoleRow
    {
        public int UserId { get; set; }
        public int RoleId { get; set; }
    }

    /// <summary>Something that somebody did. The names stay when the person or server is gone.</summary>
    public class HistoryEntry
    {
        public long Id { get; set; }
        public DateTime Time { get; set; }
        public int? UserId { get; set; }
        public string UserName { get; set; } = "";

        /// <summary>Such as "restarted the server".</summary>
        public string Action { get; set; } = "";

        /// <summary>Empty for something about the whole website.</summary>
        public string ServerId { get; set; } = "";
        public string ServerName { get; set; } = "";
    }
}
