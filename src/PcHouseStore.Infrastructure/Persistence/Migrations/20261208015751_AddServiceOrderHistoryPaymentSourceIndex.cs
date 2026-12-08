using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddServiceOrderHistoryPaymentSourceIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "uq_service_order_history_payment_transaction_source",
                table: "service_order_history",
                columns: new[] { "payment_transaction_id", "service_order_id", "shop_id", "company_id" },
                unique: true,
                filter: "payment_transaction_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "uq_service_order_history_payment_transaction_source",
                table: "service_order_history");
        }
    }
}
