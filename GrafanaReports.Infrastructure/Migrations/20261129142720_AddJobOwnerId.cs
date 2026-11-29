using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrafanaReports.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddJobOwnerId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OwnerId",
                table: "Jobs",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: new Guid("a1b2c3d4-e5f6-7890-abcd-ef1234567890"),
                column: "PasswordHash",
                value: "uKiwkTP7T/BYIR3QnWQO+HQUpA48aAqLf5R2M2VSwt6iotGGUMOTfmvdAUQP1+H9p8Yfr3ObCbwZ2lWn+UxbkRBG1s+5og29DDR4xaYD81C/C3yXXS2QrB1xLD2KdJlv6i7nqkYzrXUgQBwzrxM2GZbigk2dCoOPYI2sIZXLOZ4yL0MDEW6fIpVMk6donJxm9sAQKk0a3EYuzOzb/T2aUr2TQdMijLw7uSDyRee3RaHqZh7CtlK8JJBZ38AQ6xDq");

            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: new Guid("b2c3d4e5-f6a7-8901-bcde-f12345678901"),
                column: "PasswordHash",
                value: "qlcVlADih1BYEEGF5NNiIaKtUqnnntdbC6u/peYE/p2GMOBbNGkxTF1i5SUPWw31k8E3sqTFHaR71VYxd6G33Vby6f29jz+I9a2UtCT4RtS+5x75Ek9fcxCqliIeuNYZtATT64rZe79AFE2ghW1IAVvdzapDvD1zTJpn8BG4yQjQ5VMB8OfvhCBfW8wE0DuvHV5NS+KyVQHGFAyieK1ctxk1D3lsA4aU7NTQh9pPNUfzFBrDfnsBUHOghOqAtNVs");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "Jobs");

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
        }
    }
}
