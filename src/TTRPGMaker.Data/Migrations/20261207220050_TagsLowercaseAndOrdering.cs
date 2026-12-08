using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class TagsLowercaseAndOrdering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE \"Tags\" SET \"Name\" = lower(\"Name\");");

            migrationBuilder.Sql(@"UPDATE ""AttributeDefinitions"" a SET ""DisplayOrder"" = r.rn
    FROM (SELECT ""Id"", ROW_NUMBER() OVER (PARTITION BY ""AbilityId"" ORDER BY ""DisplayOrder"", ""Id"") AS rn
          FROM ""AttributeDefinitions"") r
    WHERE a.""Id"" = r.""Id"";");

            migrationBuilder.Sql(@"UPDATE ""EnumOptions"" o SET ""DisplayOrder"" = r.rn
    FROM (SELECT ""Id"", ROW_NUMBER() OVER (PARTITION BY ""AttributeId"" ORDER BY ""DisplayOrder"", ""Id"") AS rn
          FROM ""EnumOptions"") r
    WHERE o.""Id"" = r.""Id"";");
            migrationBuilder.AddCheckConstraint(
                name: "CK_Tags_Name_Lowercase",
                table: "Tags",
                sql: "\"Name\" = lower(\"Name\")");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Tags_Name_Lowercase",
                table: "Tags");
        }
    }
}
