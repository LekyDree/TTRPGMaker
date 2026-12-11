using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class DefaultCharactersOptionalCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DefaultCharacters_PackageId",
                table: "DefaultCharacters");

            migrationBuilder.DropIndex(
                name: "IX_DefaultCharacterCategories_DefaultCharacterId",
                table: "DefaultCharacterCategories");

            migrationBuilder.AlterColumn<Guid>(
                name: "CategoryId",
                table: "DefaultCharacterAbilities",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "DefaultCharacterId",
                table: "DefaultCharacterAbilities",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AlterColumn<Guid>(
                name: "CategoryId",
                table: "AbilityInstances",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "CharacterId",
                table: "AbilityInstances",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Data fixes for any existing rows, before the new indexes and
            // foreign keys are created. (No endpoint could create these rows
            // before this migration, so the tables are most likely empty.)

            // Fill the new parent columns from each row's category.
            migrationBuilder.Sql(@"
                UPDATE ""DefaultCharacterAbilities"" e
                SET ""DefaultCharacterId"" = c.""DefaultCharacterId""
                FROM ""DefaultCharacterCategories"" c
                WHERE e.""CategoryId"" = c.""Id"";");

            migrationBuilder.Sql(@"
                UPDATE ""AbilityInstances"" i
                SET ""CharacterId"" = c.""CharacterId""
                FROM ""CharacterCategories"" c
                WHERE i.""CategoryId"" = c.""Id"";");

            // An ability may now appear only once per template: keep the first entry.
            migrationBuilder.Sql(@"
                DELETE FROM ""DefaultCharacterAbilities"" e
                USING (
                    SELECT ""Id"", row_number() OVER (
                        PARTITION BY ""DefaultCharacterId"", ""AbilityId"" ORDER BY ""DisplayOrder"", ""Id"") AS rn
                    FROM ""DefaultCharacterAbilities""
                ) d
                WHERE e.""Id"" = d.""Id"" AND d.rn > 1;");

            // Template names are now unique per package, and category names per template:
            // number any duplicates ("Name 2", "Name 3", ...).
            migrationBuilder.Sql(@"
                UPDATE ""DefaultCharacters"" t
                SET ""Name"" = left(t.""Name"", 90) || ' ' || d.rn
                FROM (
                    SELECT ""Id"", row_number() OVER (PARTITION BY ""PackageId"", ""Name"" ORDER BY ""DisplayOrder"", ""Id"") AS rn
                    FROM ""DefaultCharacters""
                ) d
                WHERE t.""Id"" = d.""Id"" AND d.rn > 1;");

            migrationBuilder.Sql(@"
                UPDATE ""DefaultCharacterCategories"" t
                SET ""Name"" = left(t.""Name"", 90) || ' ' || d.rn
                FROM (
                    SELECT ""Id"", row_number() OVER (PARTITION BY ""DefaultCharacterId"", ""Name"" ORDER BY ""DisplayOrder"", ""Id"") AS rn
                    FROM ""DefaultCharacterCategories""
                ) d
                WHERE t.""Id"" = d.""Id"" AND d.rn > 1;");

            migrationBuilder.CreateIndex(
                name: "IX_DefaultCharacters_PackageId_Name",
                table: "DefaultCharacters",
                columns: new[] { "PackageId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DefaultCharacterCategories_DefaultCharacterId_Name",
                table: "DefaultCharacterCategories",
                columns: new[] { "DefaultCharacterId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DefaultCharacterAbilities_DefaultCharacterId_AbilityId",
                table: "DefaultCharacterAbilities",
                columns: new[] { "DefaultCharacterId", "AbilityId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AbilityInstances_CharacterId",
                table: "AbilityInstances",
                column: "CharacterId");

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityInstances_Characters_CharacterId",
                table: "AbilityInstances",
                column: "CharacterId",
                principalTable: "Characters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_DefaultCharacterAbilities_DefaultCharacters_DefaultCharacte~",
                table: "DefaultCharacterAbilities",
                column: "DefaultCharacterId",
                principalTable: "DefaultCharacters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AbilityInstances_Characters_CharacterId",
                table: "AbilityInstances");

            migrationBuilder.DropForeignKey(
                name: "FK_DefaultCharacterAbilities_DefaultCharacters_DefaultCharacte~",
                table: "DefaultCharacterAbilities");

            migrationBuilder.DropIndex(
                name: "IX_DefaultCharacters_PackageId_Name",
                table: "DefaultCharacters");

            migrationBuilder.DropIndex(
                name: "IX_DefaultCharacterCategories_DefaultCharacterId_Name",
                table: "DefaultCharacterCategories");

            migrationBuilder.DropIndex(
                name: "IX_DefaultCharacterAbilities_DefaultCharacterId_AbilityId",
                table: "DefaultCharacterAbilities");

            migrationBuilder.DropIndex(
                name: "IX_AbilityInstances_CharacterId",
                table: "AbilityInstances");

            migrationBuilder.DropColumn(
                name: "DefaultCharacterId",
                table: "DefaultCharacterAbilities");

            migrationBuilder.DropColumn(
                name: "CharacterId",
                table: "AbilityInstances");

            migrationBuilder.AlterColumn<Guid>(
                name: "CategoryId",
                table: "DefaultCharacterAbilities",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "CategoryId",
                table: "AbilityInstances",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_DefaultCharacters_PackageId",
                table: "DefaultCharacters",
                column: "PackageId");

            migrationBuilder.CreateIndex(
                name: "IX_DefaultCharacterCategories_DefaultCharacterId",
                table: "DefaultCharacterCategories",
                column: "DefaultCharacterId");
        }
    }
}
