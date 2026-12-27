using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrafanaReports.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddJobAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JobSuggestionDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SuggestionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Decision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    DecidedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DecidedByUserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobSuggestionDecisions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "JobSuggestions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobId = table.Column<Guid>(type: "uuid", nullable: false),
                    AttemptNumber = table.Column<int>(type: "integer", nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    EvidenceJson = table.Column<string>(type: "text", nullable: false),
                    Confidence = table.Column<double>(type: "double precision", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedCorrelationId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobSuggestions", x => x.Id);
                });

            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: new Guid("a1b2c3d4-e5f6-7890-abcd-ef1234567890"),
                column: "PasswordHash",
                value: "VCR4wxveHNuysJB2EeVE0rLrWCW2K1+WFpfkMYfqw147GtibD1EKF4xldLG+JxFCaz9bIoXhHrra4RtmoAsJti4ILGG1yRze/ZdQL/TSLqE1er2QJEvwIU4FVUJY75qGsdBocU0px3TQh4GqNO2S+myQOgjNBbFvuvPOP164srdh4CgRwgBXRhqYrmmtyyUWBJHFjeS14+qTqtd56JpkWkWx0AIkpZEmRKFkk7NYOVBf8iSvdWzJbrRjDulk6m7V");

            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: new Guid("b2c3d4e5-f6a7-8901-bcde-f12345678901"),
                column: "PasswordHash",
                value: "ZYRkzP7vO76ndMqfWzlODPvDiABnFfmt+vLCcMVskkX5MBPlGID4tbGWbZP8CA1W4Fggemp25Cyx4Auhe/PjAMt/JnL44RTBrI0kQHgjRysdaPbYcIOuFGO0mYF90osMinZjIuSGWn7Z5FuuD/qX2FdCFjUKwCYX5NrXZRTZ3Z3KeGTRlFHf20aZSp36uKTPR1fCvLHId7m9NQz5bZzFs83XVFl/CSUfyk0UphnpSJmYJ4G8/H3qk+CoIo7sOTY8");

            migrationBuilder.CreateIndex(
                name: "IX_JobSuggestionDecisions_SuggestionId",
                table: "JobSuggestionDecisions",
                column: "SuggestionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobSuggestions_JobId",
                table: "JobSuggestions",
                column: "JobId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobSuggestionDecisions");

            migrationBuilder.DropTable(
                name: "JobSuggestions");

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
    }
}
