using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPostingsLineageAndTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AbilityDefinitions_AbilityDefinitions_SourceId",
                table: "AbilityDefinitions");

            migrationBuilder.DropForeignKey(
                name: "FK_AbilityDefinitions_Packages_PackageId",
                table: "AbilityDefinitions");

            migrationBuilder.DropForeignKey(
                name: "FK_AbilityInstances_AbilityDefinitions_SourceId",
                table: "AbilityInstances");

            migrationBuilder.DropIndex(
                name: "IX_AbilityDefinitions_SourceId",
                table: "AbilityDefinitions");

            migrationBuilder.DropColumn(
                name: "IsPublished",
                table: "Packages");

            migrationBuilder.DropColumn(
                name: "IsPublished",
                table: "AbilityDefinitions");

            migrationBuilder.DropColumn(
                name: "SourceId",
                table: "AbilityDefinitions");

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "Packages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "Characters",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "AbilityDefinitions",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.CreateTable(
                name: "AbilityLineages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    ChildId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AbilityLineages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AbilityPostings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    PublisherId = table.Column<Guid>(type: "uuid", nullable: true),
                    PostedAbilityId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AbilityPostings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AbilityPostings_AbilityDefinitions_PostedAbilityId",
                        column: x => x.PostedAbilityId,
                        principalTable: "AbilityDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AbilityPostings_Users_PublisherId",
                        column: x => x.PublisherId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CharacterLineages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    ChildId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CharacterLineages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CharacterPostings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    PublisherId = table.Column<Guid>(type: "uuid", nullable: true),
                    PostedCharacterId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CharacterPostings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CharacterPostings_Characters_PostedCharacterId",
                        column: x => x.PostedCharacterId,
                        principalTable: "Characters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CharacterPostings_Users_PublisherId",
                        column: x => x.PublisherId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PackageLineages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    ChildId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PackageLineages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PackagePostings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    PublisherId = table.Column<Guid>(type: "uuid", nullable: true),
                    PostedPackageId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PackagePostings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PackagePostings_Packages_PostedPackageId",
                        column: x => x.PostedPackageId,
                        principalTable: "Packages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PackagePostings_Users_PublisherId",
                        column: x => x.PublisherId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Tags",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tags", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AbilityLikes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AbilityLikes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AbilityLikes_AbilityPostings_PostingId",
                        column: x => x.PostingId,
                        principalTable: "AbilityPostings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AbilityLikes_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CharacterLikes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CharacterLikes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CharacterLikes_CharacterPostings_PostingId",
                        column: x => x.PostingId,
                        principalTable: "CharacterPostings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CharacterLikes_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PackageLikes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PackageLikes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PackageLikes_PackagePostings_PostingId",
                        column: x => x.PostingId,
                        principalTable: "PackagePostings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PackageLikes_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AbilityDefinitionTags",
                columns: table => new
                {
                    AbilityDefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    TagId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AbilityDefinitionTags", x => new { x.AbilityDefinitionId, x.TagId });
                    table.ForeignKey(
                        name: "FK_AbilityDefinitionTags_AbilityDefinitions_AbilityDefinitionId",
                        column: x => x.AbilityDefinitionId,
                        principalTable: "AbilityDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AbilityDefinitionTags_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AbilityDefinitionTags_TagId",
                table: "AbilityDefinitionTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_AbilityLikes_PostingId",
                table: "AbilityLikes",
                column: "PostingId");

            migrationBuilder.CreateIndex(
                name: "IX_AbilityLikes_UserId_PostingId",
                table: "AbilityLikes",
                columns: new[] { "UserId", "PostingId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AbilityLineages_ChildId",
                table: "AbilityLineages",
                column: "ChildId");

            migrationBuilder.CreateIndex(
                name: "IX_AbilityLineages_ParentId",
                table: "AbilityLineages",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_AbilityPostings_PostedAbilityId",
                table: "AbilityPostings",
                column: "PostedAbilityId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AbilityPostings_PublisherId",
                table: "AbilityPostings",
                column: "PublisherId");

            migrationBuilder.CreateIndex(
                name: "IX_CharacterLikes_PostingId",
                table: "CharacterLikes",
                column: "PostingId");

            migrationBuilder.CreateIndex(
                name: "IX_CharacterLikes_UserId_PostingId",
                table: "CharacterLikes",
                columns: new[] { "UserId", "PostingId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CharacterLineages_ChildId",
                table: "CharacterLineages",
                column: "ChildId");

            migrationBuilder.CreateIndex(
                name: "IX_CharacterLineages_ParentId",
                table: "CharacterLineages",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_CharacterPostings_PostedCharacterId",
                table: "CharacterPostings",
                column: "PostedCharacterId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CharacterPostings_PublisherId",
                table: "CharacterPostings",
                column: "PublisherId");

            migrationBuilder.CreateIndex(
                name: "IX_PackageLikes_PostingId",
                table: "PackageLikes",
                column: "PostingId");

            migrationBuilder.CreateIndex(
                name: "IX_PackageLikes_UserId_PostingId",
                table: "PackageLikes",
                columns: new[] { "UserId", "PostingId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PackageLineages_ChildId",
                table: "PackageLineages",
                column: "ChildId");

            migrationBuilder.CreateIndex(
                name: "IX_PackageLineages_ParentId",
                table: "PackageLineages",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_PackagePostings_PostedPackageId",
                table: "PackagePostings",
                column: "PostedPackageId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PackagePostings_PublisherId",
                table: "PackagePostings",
                column: "PublisherId");

            migrationBuilder.CreateIndex(
                name: "IX_Tags_Name",
                table: "Tags",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityDefinitions_Packages_PackageId",
                table: "AbilityDefinitions",
                column: "PackageId",
                principalTable: "Packages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityInstances_AbilityDefinitions_SourceId",
                table: "AbilityInstances",
                column: "SourceId",
                principalTable: "AbilityDefinitions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AbilityDefinitions_Packages_PackageId",
                table: "AbilityDefinitions");

            migrationBuilder.DropForeignKey(
                name: "FK_AbilityInstances_AbilityDefinitions_SourceId",
                table: "AbilityInstances");

            migrationBuilder.DropTable(
                name: "AbilityDefinitionTags");

            migrationBuilder.DropTable(
                name: "AbilityLikes");

            migrationBuilder.DropTable(
                name: "AbilityLineages");

            migrationBuilder.DropTable(
                name: "CharacterLikes");

            migrationBuilder.DropTable(
                name: "CharacterLineages");

            migrationBuilder.DropTable(
                name: "PackageLikes");

            migrationBuilder.DropTable(
                name: "PackageLineages");

            migrationBuilder.DropTable(
                name: "Tags");

            migrationBuilder.DropTable(
                name: "AbilityPostings");

            migrationBuilder.DropTable(
                name: "CharacterPostings");

            migrationBuilder.DropTable(
                name: "PackagePostings");

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "Packages",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPublished",
                table: "Packages",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "Characters",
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

            migrationBuilder.AddColumn<bool>(
                name: "IsPublished",
                table: "AbilityDefinitions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceId",
                table: "AbilityDefinitions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AbilityDefinitions_SourceId",
                table: "AbilityDefinitions",
                column: "SourceId");

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityDefinitions_AbilityDefinitions_SourceId",
                table: "AbilityDefinitions",
                column: "SourceId",
                principalTable: "AbilityDefinitions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityDefinitions_Packages_PackageId",
                table: "AbilityDefinitions",
                column: "PackageId",
                principalTable: "Packages",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityInstances_AbilityDefinitions_SourceId",
                table: "AbilityInstances",
                column: "SourceId",
                principalTable: "AbilityDefinitions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
