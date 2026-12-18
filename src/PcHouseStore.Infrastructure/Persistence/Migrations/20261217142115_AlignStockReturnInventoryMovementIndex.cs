using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlignStockReturnInventoryMovementIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "uq_inventory_movement_stock_return_line",
                table: "inventory_movement");

            migrationBuilder.CreateIndex(
                name: "uq_inventory_movement_stock_return_line",
                table: "inventory_movement",
                columns: new[] { "stock_return_line_id", "shop_id", "company_id", "product_catalog_item_id" },
                unique: true,
                filter: "stock_return_line_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "uq_inventory_movement_stock_return_line",
                table: "inventory_movement");

            migrationBuilder.CreateIndex(
                name: "uq_inventory_movement_stock_return_line",
                table: "inventory_movement",
                column: "stock_return_line_id",
                unique: true,
                filter: "stock_return_line_id IS NOT NULL");
        }
    }
}
