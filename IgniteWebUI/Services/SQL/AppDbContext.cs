using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using IgniteAPI.DTOs.Instances;
using IgniteWebUI.Models.Database;

namespace IgniteWebUI.Services.SQL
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
            // Configured here because IgniteAPI, where the class lives, has no reference to EF Core.
            modelBuilder.Entity<ConfiguredInstance>().HasKey(i => i.InstanceID);
            modelBuilder.Entity<KnownPlayer>().HasKey(p => new { p.ServerId, p.PlayerId });
            modelBuilder.Entity<User>().Property(u => u.Name).UseCollation("NOCASE");
        }

    }
}
