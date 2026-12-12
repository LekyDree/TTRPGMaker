using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class FormulaResolution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FormulaError",
                table: "AttributeInstances",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FormulaError",
                table: "AttributeInstances");
        }
    }
}
