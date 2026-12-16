using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class GroupPackages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AbilityInstances_AbilityDefinitions_SourceId",
                table: "AbilityInstances");

            migrationBuilder.DropForeignKey(
                name: "FK_Characters_Packages_PackageId",
                table: "Characters");

            migrationBuilder.DropIndex(
                name: "IX_Packages_OwnerId_Name",
                table: "Packages");

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "Packages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "GroupId",
                table: "Packages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AddedById",
                table: "DefaultCharacters",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "AbilityDefinitions",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "AddedById",
                table: "AbilityDefinitions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PlayerSelections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PackageId = table.Column<Guid>(type: "uuid", nullable: true),
                    AbilityId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefaultCharacterId = table.Column<Guid>(type: "uuid", nullable: true),
                    Mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    NewPlayersRestricted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerSelections", x => x.Id);
                    table.CheckConstraint("CK_PlayerSelections_Subject", "(CASE WHEN \"PackageId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"AbilityId\" IS NULL THEN 0 ELSE 1 END + CASE WHEN \"DefaultCharacterId\" IS NULL THEN 0 ELSE 1 END) <= 1");
                    table.ForeignKey(
                        name: "FK_PlayerSelections_AbilityDefinitions_AbilityId",
                        column: x => x.AbilityId,
                        principalTable: "AbilityDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlayerSelections_DefaultCharacters_DefaultCharacterId",
                        column: x => x.DefaultCharacterId,
                        principalTable: "DefaultCharacters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlayerSelections_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlayerSelections_Packages_PackageId",
                        column: x => x.PackageId,
                        principalTable: "Packages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlayerSelectionPlayers",
                columns: table => new
                {
                    SelectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Restricted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerSelectionPlayers", x => new { x.SelectionId, x.UserId });
                    table.ForeignKey(
                        name: "FK_PlayerSelectionPlayers_PlayerSelections_SelectionId",
                        column: x => x.SelectionId,
                        principalTable: "PlayerSelections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlayerSelectionPlayers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlayerSelectionRoles",
                columns: table => new
                {
                    SelectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlayerRoleId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayerSelectionRoles", x => new { x.SelectionId, x.PlayerRoleId });
                    table.ForeignKey(
                        name: "FK_PlayerSelectionRoles_PlayerRoles_PlayerRoleId",
                        column: x => x.PlayerRoleId,
                        principalTable: "PlayerRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlayerSelectionRoles_PlayerSelections_SelectionId",
                        column: x => x.SelectionId,
                        principalTable: "PlayerSelections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Packages_GroupId_Name",
                table: "Packages",
                columns: new[] { "GroupId", "Name" },
                unique: true,
                filter: "\"GroupId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Packages_OwnerId_Name",
                table: "Packages",
                columns: new[] { "OwnerId", "Name" },
                unique: true,
                filter: "\"GroupId\" IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Packages_Owner",
                table: "Packages",
                sql: "\"OwnerId\" IS NOT NULL OR \"GroupId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DefaultCharacters_AddedById",
                table: "DefaultCharacters",
                column: "AddedById");

            migrationBuilder.CreateIndex(
                name: "IX_AbilityDefinitions_AddedById",
                table: "AbilityDefinitions",
                column: "AddedById");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AbilityDefinitions_Owner",
                table: "AbilityDefinitions",
                sql: "\"OwnerId\" IS NOT NULL OR \"PackageId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerSelectionPlayers_UserId",
                table: "PlayerSelectionPlayers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerSelectionRoles_PlayerRoleId",
                table: "PlayerSelectionRoles",
                column: "PlayerRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerSelections_AbilityId_Kind",
                table: "PlayerSelections",
                columns: new[] { "AbilityId", "Kind" },
                unique: true,
                filter: "\"AbilityId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerSelections_DefaultCharacterId_Kind",
                table: "PlayerSelections",
                columns: new[] { "DefaultCharacterId", "Kind" },
                unique: true,
                filter: "\"DefaultCharacterId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerSelections_GroupId_Kind_Rule",
                table: "PlayerSelections",
                columns: new[] { "GroupId", "Kind" },
                unique: true,
                filter: "\"PackageId\" IS NULL AND \"AbilityId\" IS NULL AND \"DefaultCharacterId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PlayerSelections_PackageId_Kind",
                table: "PlayerSelections",
                columns: new[] { "PackageId", "Kind" },
                unique: true,
                filter: "\"PackageId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityDefinitions_Users_AddedById",
                table: "AbilityDefinitions",
                column: "AddedById",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityInstances_AbilityDefinitions_SourceId",
                table: "AbilityInstances",
                column: "SourceId",
                principalTable: "AbilityDefinitions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Characters_Packages_PackageId",
                table: "Characters",
                column: "PackageId",
                principalTable: "Packages",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_DefaultCharacters_Users_AddedById",
                table: "DefaultCharacters",
                column: "AddedById",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Packages_Groups_GroupId",
                table: "Packages",
                column: "GroupId",
                principalTable: "Groups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            // Everything that exists was made by its owner.
            migrationBuilder.Sql("UPDATE \"AbilityDefinitions\" SET \"AddedById\" = \"OwnerId\";");
            migrationBuilder.Sql("UPDATE \"DefaultCharacters\" d SET \"AddedById\" = p.\"OwnerId\" FROM \"Packages\" p WHERE p.\"Id\" = d.\"PackageId\";");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AbilityDefinitions_Users_AddedById",
                table: "AbilityDefinitions");

            migrationBuilder.DropForeignKey(
                name: "FK_AbilityInstances_AbilityDefinitions_SourceId",
                table: "AbilityInstances");

            migrationBuilder.DropForeignKey(
                name: "FK_Characters_Packages_PackageId",
                table: "Characters");

            migrationBuilder.DropForeignKey(
                name: "FK_DefaultCharacters_Users_AddedById",
                table: "DefaultCharacters");

            migrationBuilder.DropForeignKey(
                name: "FK_Packages_Groups_GroupId",
                table: "Packages");

            migrationBuilder.DropTable(
                name: "PlayerSelectionPlayers");

            migrationBuilder.DropTable(
                name: "PlayerSelectionRoles");

            migrationBuilder.DropTable(
                name: "PlayerSelections");

            migrationBuilder.DropIndex(
                name: "IX_Packages_GroupId_Name",
                table: "Packages");

            migrationBuilder.DropIndex(
                name: "IX_Packages_OwnerId_Name",
                table: "Packages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Packages_Owner",
                table: "Packages");

            migrationBuilder.DropIndex(
                name: "IX_DefaultCharacters_AddedById",
                table: "DefaultCharacters");

            migrationBuilder.DropIndex(
                name: "IX_AbilityDefinitions_AddedById",
                table: "AbilityDefinitions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AbilityDefinitions_Owner",
                table: "AbilityDefinitions");

            migrationBuilder.DropColumn(
                name: "GroupId",
                table: "Packages");

            migrationBuilder.DropColumn(
                name: "AddedById",
                table: "DefaultCharacters");

            migrationBuilder.DropColumn(
                name: "AddedById",
                table: "AbilityDefinitions");

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "Packages",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "AbilityDefinitions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Packages_OwnerId_Name",
                table: "Packages",
                columns: new[] { "OwnerId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityInstances_AbilityDefinitions_SourceId",
                table: "AbilityInstances",
                column: "SourceId",
                principalTable: "AbilityDefinitions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Characters_Packages_PackageId",
                table: "Characters",
                column: "PackageId",
                principalTable: "Packages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
