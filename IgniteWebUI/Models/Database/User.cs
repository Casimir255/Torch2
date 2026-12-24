namespace IgniteWebUI.Models.Database
{
    public class User
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string PasswordHash { get; set; } = "";

        /// <summary>Changes with the password. Logins made with an older stamp stop working.</summary>
        public string SecurityStamp { get; set; } = "";

        /// <summary>One user may always do everything, so nobody can lock everybody out.</summary>
        public bool IsOwner { get; set; }

        public DateTime CreatedAt { get; set; }
    }
}
