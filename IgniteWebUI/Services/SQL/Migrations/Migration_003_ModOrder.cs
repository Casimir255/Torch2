using FluentMigrator;

namespace IgniteWebUI.Services.SQL.Migrations
{
    [Migration(3, "The order of the mods in a list")]
    public class Migration_003_ModOrder : Migration
    {
        public override void Up()
        {
            Alter.Table("Mods").AddColumn("SortOrder").AsInt32().NotNullable().WithDefaultValue(0);

            // Until now mods showed in the order they were added.
            Execute.Sql("UPDATE Mods SET SortOrder = Id");
        }

        public override void Down()
        {
            Delete.Column("SortOrder").FromTable("Mods");
        }
    }
}
