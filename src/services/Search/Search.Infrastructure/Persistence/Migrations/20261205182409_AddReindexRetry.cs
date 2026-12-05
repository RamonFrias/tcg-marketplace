using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Search.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReindexRetry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "attempts",
                schema: "search",
                table: "reindex_requests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "last_error",
                schema: "search",
                table: "reindex_requests",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "next_attempt_at",
                schema: "search",
                table: "reindex_requests",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "attempts",
                schema: "search",
                table: "reindex_requests");

            migrationBuilder.DropColumn(
                name: "last_error",
                schema: "search",
                table: "reindex_requests");

            migrationBuilder.DropColumn(
                name: "next_attempt_at",
                schema: "search",
                table: "reindex_requests");
        }
    }
}
