using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateDeleteBehaviors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AbilityDefinitionTags_Tags_TagId",
                table: "AbilityDefinitionTags");

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityDefinitionTags_Tags_TagId",
                table: "AbilityDefinitionTags",
                column: "TagId",
                principalTable: "Tags",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AbilityDefinitionTags_Tags_TagId",
                table: "AbilityDefinitionTags");

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityDefinitionTags_Tags_TagId",
                table: "AbilityDefinitionTags",
                column: "TagId",
                principalTable: "Tags",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
