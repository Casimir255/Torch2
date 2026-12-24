using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Torch2.API.DTOs.Instances;
using Torch2.Web.Models.Database;

namespace Torch2.Web.Services.SQL
{
    public class AppDbContext : DbContext
    {
        //Saved Instances
        public DbSet<ConfiguredInstance> ConfiguredInstances { get; set; }

        //Mod Lists and Mods
        public DbSet<ModList> ModLists { get; set; }
        public DbSet<Mod> Mods { get; set; }

        public DbSet<Machine> Machines { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<KnownPlayer> KnownPlayers { get; set; }
        public DbSet<RoleRow> Roles { get; set; }
        public DbSet<RoleExceptionRow> RoleExceptions { get; set; }
        public DbSet<UserRoleRow> UserRoles { get; set; }
        public DbSet<HistoryEntry> History { get; set; }

        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
            this.SaveChangesFailed += AppDbContext_SaveChangesFailed;
        }

        private void AppDbContext_SaveChangesFailed(object? sender, SaveChangesFailedEventArgs e)
        {
            Console.WriteLine("SaveChangesFailed: " + e.Exception.Message);
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Configured here because Torch2.API, where the class lives, has no reference to EF Core.
            modelBuilder.Entity<ConfiguredInstance>().HasKey(i => i.InstanceID);
            modelBuilder.Entity<KnownPlayer>().HasKey(p => new { p.ServerId, p.PlayerId });
            modelBuilder.Entity<RoleRow>().Property(r => r.Id).ValueGeneratedNever();
            modelBuilder.Entity<RoleExceptionRow>().HasKey(e => new { e.RoleId, e.ServerId });
            modelBuilder.Entity<UserRoleRow>().HasKey(r => new { r.UserId, r.RoleId });
            modelBuilder.Entity<User>().Property(u => u.Name).UseCollation("NOCASE");
        }

    }
}
