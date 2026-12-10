using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class PackagesUniqueNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Packages_OwnerId",
                table: "Packages");

            migrationBuilder.DropIndex(
                name: "IX_AbilityDefinitions_PackageId",
                table: "AbilityDefinitions");

            migrationBuilder.CreateIndex(
                name: "IX_Packages_OwnerId_Name",
                table: "Packages",
                columns: new[] { "OwnerId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AbilityDefinitions_PackageId_Name",
                table: "AbilityDefinitions",
                columns: new[] { "PackageId", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Packages_OwnerId_Name",
                table: "Packages");

            migrationBuilder.DropIndex(
                name: "IX_AbilityDefinitions_PackageId_Name",
                table: "AbilityDefinitions");

            migrationBuilder.CreateIndex(
                name: "IX_Packages_OwnerId",
                table: "Packages",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_AbilityDefinitions_PackageId",
                table: "AbilityDefinitions",
                column: "PackageId");
        }
    }
}
