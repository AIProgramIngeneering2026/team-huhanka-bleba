using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrafanaReports.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddIdempotencyKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IdempotencyKeys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RequestBodyHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    JobId = table.Column<Guid>(type: "uuid", nullable: true),
                    StatusCode = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdempotencyKeys", x => x.Id);
                });

            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: new Guid("a1b2c3d4-e5f6-7890-abcd-ef1234567890"),
                column: "PasswordHash",
                value: "X9TsNyrVtqyrPZP6CLmLtakiJYe3ALuLz8vUO2anrMNPS2e22ZBmvMMR3nNC5axOvhPepfO45KhbHe8LN27yxVzWLsWMFyyBSQWF+w2NgQkDikQixu8+BdcR+DKikv6OrbXVDpS5GUQ4m/iSBqNL5CZYsyQjHZjnpN7IV6YkYqg/rX40Fp4Lp75H3Wx4RZ8jEgdPJPCG101tZ8rsyNMhR2yAYmo5QsHhAa6TJPlWOBvFgjURklZrhdkYG6pkXwkd");

            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: new Guid("b2c3d4e5-f6a7-8901-bcde-f12345678901"),
                column: "PasswordHash",
                value: "/ILYi4/4S4579RGkjLzGS6Hl+BKAYV2+yTT+hxb0UPzkSF0UZMAcNeUca/7/tsAwFBTMe7iyr5rtL//1WWl1TsccJDeL2rVZvbedTp0anDd0qC9rPCXxXVXgPOxByMkT8vE42+nE/s27G1NOslOKohsbO756uK2VC5QWyy+PuzMOoYXFPYGndYpVkW8aXSSRxvFHY/YVGJvO3Kp/UE4pIgGQMxSrV5RbznX1AwNFajAo46+K1Z2SUlU2ShQrv6l9");

            migrationBuilder.CreateIndex(
                name: "IX_IdempotencyKeys_Key",
                table: "IdempotencyKeys",
                column: "Key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IdempotencyKeys");

            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: new Guid("a1b2c3d4-e5f6-7890-abcd-ef1234567890"),
                column: "PasswordHash",
                value: "pUwUmmKAFGV80jqWI7qFIVZB0nfWHG+pP9DyqH23fngVRMazaXtLMR5Nq8KY6dSZCiBbJWcBDNlM0Og76afhhdy3pbx2SWEV4ZlwOQY/CKXPDHJbkqQUYIIopC+YFhIXhbJ7H0iBLDEdMLxA0ZDw6PerLODvHE/HEpooLylS+TCNOwOd29lfMx7MXiLWJjB3d1g6WG89m4XLTXq2CUS8vdQqKLIk5IoWiMpLrgjXVZjWcjWhDOMZqgX+fHXr2sDj");

            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: new Guid("b2c3d4e5-f6a7-8901-bcde-f12345678901"),
                column: "PasswordHash",
                value: "zAdtssa3oIxQC6Gw4K4bFWVPO1qjT2wEiQeC1Qg4oLyH81ojdtWuKt+A8TbJldQsO65co3caAjkFXEPSZNotJ/skQ0AfQe47MugpuDD5B4VooL/e86a6qYhuI6DFyEoshlLv6/2HgdmwGPHTz0hwAHvm7oVfQi8ROF9FNQwWygZ7am8EEfFuRxS3wDNPbY/ciFFUTtAFwsV75MqODmsBVd8NTUNLPbfr+IFEJXw0TjN8U8fVZ+mK+xoglo+oDHHn");
        }
    }
}
