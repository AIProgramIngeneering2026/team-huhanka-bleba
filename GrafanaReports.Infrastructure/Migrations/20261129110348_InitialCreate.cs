using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace GrafanaReports.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Jobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    State = table.Column<string>(type: "text", nullable: false),
                    LastExecutedOperationName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    LastStateBeforeRetry = table.Column<string>(type: "text", nullable: true),
                    Strategy = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Jobs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Username = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    PasswordHash = table.Column<string>(type: "text", nullable: false),
                    Role = table.Column<string>(type: "text", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "Users",
                columns: new[] { "Id", "IsActive", "PasswordHash", "Role", "Username" },
                values: new object[,]
                {
                    { new Guid("a1b2c3d4-e5f6-7890-abcd-ef1234567890"), true, "pUwUmmKAFGV80jqWI7qFIVZB0nfWHG+pP9DyqH23fngVRMazaXtLMR5Nq8KY6dSZCiBbJWcBDNlM0Og76afhhdy3pbx2SWEV4ZlwOQY/CKXPDHJbkqQUYIIopC+YFhIXhbJ7H0iBLDEdMLxA0ZDw6PerLODvHE/HEpooLylS+TCNOwOd29lfMx7MXiLWJjB3d1g6WG89m4XLTXq2CUS8vdQqKLIk5IoWiMpLrgjXVZjWcjWhDOMZqgX+fHXr2sDj", "Administrator", "admin" },
                    { new Guid("b2c3d4e5-f6a7-8901-bcde-f12345678901"), true, "zAdtssa3oIxQC6Gw4K4bFWVPO1qjT2wEiQeC1Qg4oLyH81ojdtWuKt+A8TbJldQsO65co3caAjkFXEPSZNotJ/skQ0AfQe47MugpuDD5B4VooL/e86a6qYhuI6DFyEoshlLv6/2HgdmwGPHTz0hwAHvm7oVfQi8ROF9FNQwWygZ7am8EEfFuRxS3wDNPbY/ciFFUTtAFwsV75MqODmsBVd8NTUNLPbfr+IFEJXw0TjN8U8fVZ+mK+xoglo+oDHHn", "Viewer", "viewer" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_Username",
                table: "Users",
                column: "Username",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Jobs");

            migrationBuilder.DropTable(
                name: "Users");
        }
    }
}
