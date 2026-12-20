using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrafanaReports.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddJobCreatedCorrelationId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CreatedCorrelationId",
                table: "Jobs",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedCorrelationId",
                table: "Jobs");
        }
    }
}
