using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class AttributeDescriptionAndDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"UPDATE ""AttributeDefinitions"" SET ""DefaultValue"" = '0'
    WHERE ""Type"" = 'Number' AND ""Formula"" IS NULL
      AND (""DefaultValue"" IS NULL OR btrim(""DefaultValue"") !~ '^[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)$');");

            migrationBuilder.Sql(@"UPDATE ""AttributeDefinitions""
    SET ""DefaultValue"" = CASE WHEN lower(btrim(""DefaultValue"")) = 'true' THEN 'true' ELSE 'false' END
    WHERE ""Type"" = 'Boolean' AND ""Formula"" IS NULL;");

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "AttributeInstances",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "AttributeDefinitions",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Description",
                table: "AttributeInstances");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "AttributeDefinitions");
        }
    }
}
