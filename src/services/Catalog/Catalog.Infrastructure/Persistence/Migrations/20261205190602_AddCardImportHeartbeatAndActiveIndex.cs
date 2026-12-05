using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCardImportHeartbeatAndActiveIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "heartbeat_at",
                schema: "catalog",
                table: "card_imports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_card_imports_active_set",
                schema: "catalog",
                table: "card_imports",
                columns: new[] { "game", "set_code" },
                unique: true,
                filter: "status IN ('Pending', 'Running')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_card_imports_active_set",
                schema: "catalog",
                table: "card_imports");

            migrationBuilder.DropColumn(
                name: "heartbeat_at",
                schema: "catalog",
                table: "card_imports");
        }
    }
}
