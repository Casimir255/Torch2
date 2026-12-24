using FluentMigrator;
using IgniteWebUI.Services.Accounts;

namespace IgniteWebUI.Services.SQL.Migrations
{
    [Migration(5, "Roles, and the history of who did what")]
    public class Migration_005_Roles : Migration
    {
        private const int Everyone = 1;
        private const int Administrator = 5;

        public override void Up()
        {
            Create.Table("Roles")
                .WithColumn("Id").AsInt32().NotNullable().PrimaryKey()
                .WithColumn("Name").AsString().NotNullable()
                .WithColumn("Color").AsString().NotNullable()
                .WithColumn("Position").AsInt32().NotNullable()
                .WithColumn("IsEveryone").AsBoolean().NotNullable()
                .WithColumn("OnAllServers").AsBoolean().NotNullable()
                .WithColumn("Servers").AsString(int.MaxValue).NotNullable()
                .WithColumn("Permissions").AsString(int.MaxValue).NotNullable();

            Create.Table("RoleExceptions")
                .WithColumn("RoleId").AsInt32().NotNullable().PrimaryKey()
                .WithColumn("ServerId").AsString().NotNullable().PrimaryKey()
                .WithColumn("Allow").AsString(int.MaxValue).NotNullable()
                .WithColumn("Deny").AsString(int.MaxValue).NotNullable();

            Create.Table("UserRoles")
                .WithColumn("UserId").AsInt32().NotNullable().PrimaryKey()
                .WithColumn("RoleId").AsInt32().NotNullable().PrimaryKey();

            Create.Table("History")
                .WithColumn("Id").AsInt64().PrimaryKey().Identity()
                .WithColumn("Time").AsDateTime().NotNullable()
                .WithColumn("UserId").AsInt32().Nullable()
                .WithColumn("UserName").AsString().NotNullable()
                .WithColumn("Action").AsString().NotNullable()
                .WithColumn("ServerId").AsString().NotNullable()
                .WithColumn("ServerName").AsString().NotNullable();

            Alter.Table("Users").AddColumn("IsOwner").AsBoolean().NotNullable().WithDefaultValue(false);

            AddRole(Everyone, "Everyone", "#a5a4b3", 0);
            AddRole(2, "Viewer", "#6aa5f0", 1, Viewer);
            AddRole(3, "Moderator", "#5fb8a5", 2, Moderator);
            AddRole(4, "Manager", "#f0c25c", 3, Manager);
            AddRole(Administrator, "Administrator", "#e8736f", 4, Permissions.Administrator);

            // Nobody loses anything: the first user becomes the owner, and the others may still do everything.
            Execute.Sql("UPDATE Users SET IsOwner = 1 WHERE Id = (SELECT MIN(Id) FROM Users)");
            Execute.Sql($"INSERT INTO UserRoles (UserId, RoleId) SELECT Id, {Administrator} FROM Users WHERE IsOwner = 0");
        }

        public override void Down()
        {
            Delete.Column("IsOwner").FromTable("Users");
            Delete.Table("History");
            Delete.Table("UserRoles");
            Delete.Table("RoleExceptions");
            Delete.Table("Roles");
        }

        private static readonly string[] Viewer = [Permissions.ViewServer, Permissions.ReadLogs, Permissions.ReadChat, Permissions.ViewPlayers];

        private static readonly string[] Moderator = [.. Viewer, Permissions.KickPlayers, Permissions.BanPlayers];

        private static readonly string[] Manager =
        [
            .. Moderator, Permissions.StartStop, Permissions.ForceStop, Permissions.ChangeSettings, Permissions.ChangeDashboard, Permissions.ViewHistory,
            Permissions.ChangeRanks, Permissions.ChangeWorldSettings, Permissions.ManageWorlds, Permissions.ChooseMods,
            Permissions.MakeBackups, Permissions.RestoreBackups, Permissions.DownloadBackups, Permissions.DeleteBackups, Permissions.DeleteServer,
            Permissions.ReadFiles, Permissions.ChoosePlugins, Permissions.ChangePluginSettings, Permissions.UsePluginPages
        ];

        private void AddRole(int id, string name, string color, int position, params string[] permissions) => Insert.IntoTable("Roles").Row(new
        {
            Id = id, Name = name, Color = color, Position = position, IsEveryone = id == Everyone, OnAllServers = true, Servers = "", Permissions = string.Join(',', permissions)
        });
    }
}
