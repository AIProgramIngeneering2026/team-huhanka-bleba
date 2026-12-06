using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrafanaReports.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddJobExecutionHistories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JobExecutionHistories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Success = table.Column<bool>(type: "boolean", nullable: false),
                    ResultData = table.Column<string>(type: "text", nullable: true),
                    ErrorText = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true),
                    AttemptNumber = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobExecutionHistories", x => x.Id);
                });

            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: new Guid("a1b2c3d4-e5f6-7890-abcd-ef1234567890"),
                column: "PasswordHash",
                value: "sWvXZDMbqX7v13cPva++yMeGFTOJWZVxIPNm5AEjqZN46eDQs4qJml38z/ClmUw0slzcqego3970vRUrYp6ezvlkPb6ovfXh8R1xtZ0VVotGmXCbk/zB3JpG9/muFeFaXPHVV+DkrxYBWBEkmmAa+uYFHeQ0QSI/VYryHVCyWBlGsGBtn5kG+copvU5u2LnCl+f4jC10MIGbt8Ep0bcbhoxbRhOBFzQPCccz8RXWcntxagfY+iEFO3EN1zIS82m6");

            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: new Guid("b2c3d4e5-f6a7-8901-bcde-f12345678901"),
                column: "PasswordHash",
                value: "9rVxrEq9IWtfQvla2p12Ej05OkTU3ZuIXpSRpf1vSGirJJTREe9aWBJhbeXACGHuN569S/IesnBOWtAOMvNAhGtYnPLETfldC6Zg6lI5fV1PbJRNZj3bPmOR4tLkcXPhlgqgICLbaUApzySgBXoPBdVjJfCMw7E5cTQxR7d4D3rXAh/C2a7Ui4JSw+/uM1ZyXc4Bd51iqsZsQzerZHj9ph3+N+/hStjMrO/JOcMG/ZqcuDiTpkKm/ngzzlSe40s0");

            migrationBuilder.CreateIndex(
                name: "IX_JobExecutionHistories_JobId",
                table: "JobExecutionHistories",
                column: "JobId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobExecutionHistories");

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
        }
    }
}
