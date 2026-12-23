using FluentMigrator;

namespace IgniteWebUI.Services.SQL.Migrations
{
    [Migration(4, "The players of each server")]
    public class Migration_004_Players : Migration
    {
        public override void Up()
        {
            Create.Table("KnownPlayers")
                .WithColumn("ServerId").AsString().NotNullable().PrimaryKey()
                .WithColumn("PlayerId").AsString().NotNullable().PrimaryKey()
                .WithColumn("GameId").AsString().NotNullable()
                .WithColumn("Name").AsString().NotNullable()
                .WithColumn("Rank").AsString().NotNullable()
                .WithColumn("IsBanned").AsBoolean().NotNullable()
                .WithColumn("ProfileUrl").AsString().Nullable()
                .WithColumn("LastSeen").AsDateTime().Nullable();
        }

        public override void Down() => Delete.Table("KnownPlayers");
    }
}
