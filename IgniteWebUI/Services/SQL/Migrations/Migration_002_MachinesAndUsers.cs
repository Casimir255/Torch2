using FluentMigrator;

namespace IgniteWebUI.Services.SQL.Migrations
{
    [Migration(2, "Machines, users, and the machine and game of each instance")]
    public class Migration_002_MachinesAndUsers : Migration
    {
        public override void Up()
        {
            Create.Table("Machines")
                .WithColumn("Id").AsString().PrimaryKey().NotNullable()
                .WithColumn("Name").AsString().NotNullable()
                .WithColumn("KeyHash").AsString().NotNullable()
                .WithColumn("CreatedAt").AsDateTime().NotNullable()
                .WithColumn("LastSeen").AsDateTime().Nullable();

            Create.Table("Users")
                .WithColumn("Id").AsInt32().PrimaryKey().Identity()
                .WithColumn("Name").AsCustom("TEXT COLLATE NOCASE").NotNullable()
                .WithColumn("PasswordHash").AsString().NotNullable()
                .WithColumn("SecurityStamp").AsString().NotNullable()
                .WithColumn("CreatedAt").AsDateTime().NotNullable();

            Create.Index("IX_Users_Name").OnTable("Users").OnColumn("Name").Ascending().WithOptions().Unique();

            // Instances from before the manager keep empty values here and aren't shown any more.
            Alter.Table("ConfiguredInstances")
                .AddColumn("MachineId").AsString().Nullable()
                .AddColumn("GameId").AsString().Nullable();
        }

        public override void Down()
        {
            Delete.Column("MachineId").Column("GameId").FromTable("ConfiguredInstances");
            Delete.Table("Users");
            Delete.Table("Machines");
        }
    }
}
