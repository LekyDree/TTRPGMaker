using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class CharactersAndAbilityInstances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CharacterCategories_CharacterId",
                table: "CharacterCategories");

            migrationBuilder.DropIndex(
                name: "IX_AttributeInstances_AbilityInstanceId",
                table: "AttributeInstances");

            migrationBuilder.DropIndex(
                name: "IX_AbilityInstances_CharacterId",
                table: "AbilityInstances");

            migrationBuilder.AlterColumn<Guid>(
                name: "PackageId",
                table: "Characters",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.CreateIndex(
                name: "IX_CharacterCategories_CharacterId_Name",
                table: "CharacterCategories",
                columns: new[] { "CharacterId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttributeInstances_AbilityInstanceId_Name",
                table: "AttributeInstances",
                columns: new[] { "AbilityInstanceId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AbilityInstances_CharacterId_Name",
                table: "AbilityInstances",
                columns: new[] { "CharacterId", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CharacterCategories_CharacterId_Name",
                table: "CharacterCategories");

            migrationBuilder.DropIndex(
                name: "IX_AttributeInstances_AbilityInstanceId_Name",
                table: "AttributeInstances");

            migrationBuilder.DropIndex(
                name: "IX_AbilityInstances_CharacterId_Name",
                table: "AbilityInstances");

            migrationBuilder.AlterColumn<Guid>(
                name: "PackageId",
                table: "Characters",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CharacterCategories_CharacterId",
                table: "CharacterCategories",
                column: "CharacterId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributeInstances_AbilityInstanceId",
                table: "AttributeInstances",
                column: "AbilityInstanceId");

            migrationBuilder.CreateIndex(
                name: "IX_AbilityInstances_CharacterId",
                table: "AbilityInstances",
                column: "CharacterId");
        }
    }
}
