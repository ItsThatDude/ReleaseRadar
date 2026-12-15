using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReleaseRadar.Data.EntityFramework.Migrations
{
    /// <inheritdoc />
    public partial class version_events : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DetectedAt",
                table: "Releases",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.CreateTable(
                name: "InventoryVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: false),
                    DetectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SourceId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryVersions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Releases_SourceId_Version",
                table: "Releases",
                columns: new[] { "SourceId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryVersions_SourceId_Name_Version",
                table: "InventoryVersions",
                columns: new[] { "SourceId", "Name", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InventoryVersions");

            migrationBuilder.DropIndex(
                name: "IX_Releases_SourceId_Version",
                table: "Releases");

            migrationBuilder.DropColumn(
                name: "DetectedAt",
                table: "Releases");
        }
    }
}
