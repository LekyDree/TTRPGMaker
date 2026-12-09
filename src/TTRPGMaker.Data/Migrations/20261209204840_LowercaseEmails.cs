using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TTRPGMaker.Data.Migrations
{
    /// <inheritdoc />
    public partial class LowercaseEmails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE \"Users\" SET \"Email\" = lower(btrim(\"Email\"));");
            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Email_Lowercase",
                table: "Users",
                sql: "\"Email\" = lower(\"Email\")");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Email_Lowercase",
                table: "Users");
        }
    }
}
