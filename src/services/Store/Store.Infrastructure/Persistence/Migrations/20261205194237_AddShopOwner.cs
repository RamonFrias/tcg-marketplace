using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Store.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShopOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "owner_id",
                schema: "store",
                table: "shops",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_shops_owner_id",
                schema: "store",
                table: "shops",
                column: "owner_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_shops_owner_id",
                schema: "store",
                table: "shops");

            migrationBuilder.DropColumn(
                name: "owner_id",
                schema: "store",
                table: "shops");
        }
    }
}
