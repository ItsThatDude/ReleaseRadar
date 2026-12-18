using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReleaseRadar.Data.EntityFramework.Migrations
{
    /// <inheritdoc />
    public partial class watch_link : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByInventoryWatchId",
                table: "ReleaseWatchConfigurations",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedByInventoryWatchId",
                table: "ReleaseWatchConfigurations");
        }
    }
}
