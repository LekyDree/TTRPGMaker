using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class Community : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Published content no longer lives as ownerless rows (it's a JSON
            // snapshot on PostingVersions now), so OwnerId becomes required.
            // Clear out any ownerless rows first; none were ever created, but the
            // NOT NULL change would fail on one.
            migrationBuilder.Sql("DELETE FROM \"Characters\" WHERE \"OwnerId\" IS NULL;");
            migrationBuilder.Sql("DELETE FROM \"Packages\" WHERE \"OwnerId\" IS NULL;");
            migrationBuilder.Sql("DELETE FROM \"AbilityDefinitions\" WHERE \"OwnerId\" IS NULL;");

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

            migrationBuilder.AddColumn<Guid>(
                name: "OriginPostingId",
                table: "Packages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "Characters",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OriginPostingId",
                table: "Characters",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OriginPostingId",
                table: "AbilityInstances",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerId",
                table: "AbilityDefinitions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OriginPostingId",
                table: "AbilityDefinitions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PostingLineages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    ChildPostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentPostingId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostingLineages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Postings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PublisherId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    LikeCount = table.Column<int>(type: "integer", nullable: false),
                    DownloadCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastVersionAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Postings", x => x.Id);
                    table.CheckConstraint("CK_Postings_DownloadCount", "\"DownloadCount\" >= 0");
                    table.CheckConstraint("CK_Postings_LikeCount", "\"LikeCount\" >= 0");
                    table.ForeignKey(
                        name: "FK_Postings_Users_PublisherId",
                        column: x => x.PublisherId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PostingId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    ReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Notifications_Postings_PostingId",
                        column: x => x.PostingId,
                        principalTable: "Postings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Notifications_Users_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Notifications_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PostingCollaborators",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    InvitedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    RespondedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostingCollaborators", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PostingCollaborators_Postings_PostingId",
                        column: x => x.PostingId,
                        principalTable: "Postings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PostingCollaborators_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PostingCredits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreditedUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ViaPostingId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostingCredits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PostingCredits_Postings_PostingId",
                        column: x => x.PostingId,
                        principalTable: "Postings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PostingDownloads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostingDownloads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PostingDownloads_Postings_PostingId",
                        column: x => x.PostingId,
                        principalTable: "Postings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PostingDownloads_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PostingLikes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostingLikes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PostingLikes_Postings_PostingId",
                        column: x => x.PostingId,
                        principalTable: "Postings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PostingLikes_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PostingTags",
                columns: table => new
                {
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    TagId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostingTags", x => new { x.PostingId, x.TagId });
                    table.ForeignKey(
                        name: "FK_PostingTags_Postings_PostingId",
                        column: x => x.PostingId,
                        principalTable: "Postings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PostingTags_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PostingVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ReleaseNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Content = table.Column<string>(type: "jsonb", nullable: true),
                    RequiredPackagePostingId = table.Column<Guid>(type: "uuid", nullable: true),
                    PackageRequirement = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    OriginPostingIds = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostingVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PostingVersions_Postings_PostingId",
                        column: x => x.PostingId,
                        principalTable: "Postings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PostingVersions_Postings_RequiredPackagePostingId",
                        column: x => x.RequiredPackagePostingId,
                        principalTable: "Postings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Packages_OriginPostingId",
                table: "Packages",
                column: "OriginPostingId");

            migrationBuilder.CreateIndex(
                name: "IX_Characters_OriginPostingId",
                table: "Characters",
                column: "OriginPostingId");

            migrationBuilder.CreateIndex(
                name: "IX_AbilityInstances_OriginPostingId",
                table: "AbilityInstances",
                column: "OriginPostingId");

            migrationBuilder.CreateIndex(
                name: "IX_AbilityDefinitions_OriginPostingId",
                table: "AbilityDefinitions",
                column: "OriginPostingId");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_ActorId",
                table: "Notifications",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_PostingId",
                table: "Notifications",
                column: "PostingId");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_UserId_CreatedAt",
                table: "Notifications",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PostingCollaborators_PostingId_UserId",
                table: "PostingCollaborators",
                columns: new[] { "PostingId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PostingCollaborators_UserId_Status",
                table: "PostingCollaborators",
                columns: new[] { "UserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PostingCredits_PostingId_CreditedUserId_ViaPostingId",
                table: "PostingCredits",
                columns: new[] { "PostingId", "CreditedUserId", "ViaPostingId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PostingCredits_ViaPostingId_CreditedUserId",
                table: "PostingCredits",
                columns: new[] { "ViaPostingId", "CreditedUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_PostingDownloads_PostingId_CreatedAt",
                table: "PostingDownloads",
                columns: new[] { "PostingId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PostingDownloads_UserId_PostingId",
                table: "PostingDownloads",
                columns: new[] { "UserId", "PostingId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PostingLikes_PostingId_CreatedAt",
                table: "PostingLikes",
                columns: new[] { "PostingId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PostingLikes_UserId_PostingId",
                table: "PostingLikes",
                columns: new[] { "UserId", "PostingId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PostingLineages_ChildPostingId_ParentPostingId",
                table: "PostingLineages",
                columns: new[] { "ChildPostingId", "ParentPostingId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PostingLineages_ParentPostingId",
                table: "PostingLineages",
                column: "ParentPostingId");

            migrationBuilder.CreateIndex(
                name: "IX_Postings_Kind_Status_DownloadCount",
                table: "Postings",
                columns: new[] { "Kind", "Status", "DownloadCount" });

            migrationBuilder.CreateIndex(
                name: "IX_Postings_Kind_Status_LikeCount",
                table: "Postings",
                columns: new[] { "Kind", "Status", "LikeCount" });

            migrationBuilder.CreateIndex(
                name: "IX_Postings_Kind_Status_Name",
                table: "Postings",
                columns: new[] { "Kind", "Status", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_Postings_Kind_Status_PublishedAt",
                table: "Postings",
                columns: new[] { "Kind", "Status", "PublishedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Postings_PublisherId",
                table: "Postings",
                column: "PublisherId");

            migrationBuilder.CreateIndex(
                name: "IX_PostingTags_TagId",
                table: "PostingTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_PostingVersions_PostingId_Pending",
                table: "PostingVersions",
                column: "PostingId",
                unique: true,
                filter: "\"PublishedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PostingVersions_PostingId_VersionNumber",
                table: "PostingVersions",
                columns: new[] { "PostingId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PostingVersions_RequiredPackagePostingId",
                table: "PostingVersions",
                column: "RequiredPackagePostingId");

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityDefinitions_Postings_OriginPostingId",
                table: "AbilityDefinitions",
                column: "OriginPostingId",
                principalTable: "Postings",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_AbilityInstances_Postings_OriginPostingId",
                table: "AbilityInstances",
                column: "OriginPostingId",
                principalTable: "Postings",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Characters_Postings_OriginPostingId",
                table: "Characters",
                column: "OriginPostingId",
                principalTable: "Postings",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Packages_Postings_OriginPostingId",
                table: "Packages",
                column: "OriginPostingId",
                principalTable: "Postings",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AbilityDefinitions_Postings_OriginPostingId",
                table: "AbilityDefinitions");

            migrationBuilder.DropForeignKey(
                name: "FK_AbilityInstances_Postings_OriginPostingId",
                table: "AbilityInstances");

            migrationBuilder.DropForeignKey(
                name: "FK_Characters_Postings_OriginPostingId",
                table: "Characters");

            migrationBuilder.DropForeignKey(
                name: "FK_Packages_Postings_OriginPostingId",
                table: "Packages");

            migrationBuilder.DropTable(
                name: "Notifications");

            migrationBuilder.DropTable(
                name: "PostingCollaborators");

            migrationBuilder.DropTable(
                name: "PostingCredits");

            migrationBuilder.DropTable(
                name: "PostingDownloads");

            migrationBuilder.DropTable(
                name: "PostingLikes");

            migrationBuilder.DropTable(
                name: "PostingLineages");

            migrationBuilder.DropTable(
                name: "PostingTags");

            migrationBuilder.DropTable(
                name: "PostingVersions");

            migrationBuilder.DropTable(
                name: "Postings");

            migrationBuilder.DropIndex(
                name: "IX_Packages_OriginPostingId",
                table: "Packages");

            migrationBuilder.DropIndex(
                name: "IX_Characters_OriginPostingId",
                table: "Characters");

            migrationBuilder.DropIndex(
                name: "IX_AbilityInstances_OriginPostingId",
                table: "AbilityInstances");

            migrationBuilder.DropIndex(
                name: "IX_AbilityDefinitions_OriginPostingId",
                table: "AbilityDefinitions");

            migrationBuilder.DropColumn(
                name: "OriginPostingId",
                table: "Packages");

            migrationBuilder.DropColumn(
                name: "OriginPostingId",
                table: "Characters");

            migrationBuilder.DropColumn(
                name: "OriginPostingId",
                table: "AbilityInstances");

            migrationBuilder.DropColumn(
                name: "OriginPostingId",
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
                    PostedAbilityId = table.Column<Guid>(type: "uuid", nullable: false),
                    PublisherId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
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
                    PostedCharacterId = table.Column<Guid>(type: "uuid", nullable: false),
                    PublisherId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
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
                    PostedPackageId = table.Column<Guid>(type: "uuid", nullable: false),
                    PublisherId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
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
                name: "AbilityLikes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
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
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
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
                    PostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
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
        }
    }
}
