using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261216010000_AddSaleSettlementConsumptionMovement")]
public sealed class AddSaleSettlementConsumptionMovement : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE inventory_movement
                DROP CONSTRAINT ck_inventory_movement_kind_delta,
                DROP CONSTRAINT ck_inventory_movement_reservation_line;

            ALTER TABLE inventory_movement
                ADD CONSTRAINT ck_inventory_movement_kind_delta
                    CHECK (
                        (movement_kind IN ('RECEIPT', 'ADJUSTMENT_IN', 'SERVICE_CONSUMPTION_REVERSAL') AND quantity_delta > 0)
                        OR
                        (movement_kind IN ('ADJUSTMENT_OUT', 'SERVICE_CONSUMPTION', 'SALE_CONSUMPTION') AND quantity_delta < 0)
                    ),
                ADD CONSTRAINT ck_inventory_movement_reservation_line
                    CHECK (
                        (movement_kind IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL') AND inventory_reservation_line_id IS NOT NULL)
                        OR movement_kind = 'SALE_CONSUMPTION'
                        OR (movement_kind NOT IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL', 'SALE_CONSUMPTION') AND inventory_reservation_line_id IS NULL)
                    );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE inventory_movement
                DROP CONSTRAINT ck_inventory_movement_kind_delta,
                DROP CONSTRAINT ck_inventory_movement_reservation_line;

            ALTER TABLE inventory_movement
                ADD CONSTRAINT ck_inventory_movement_kind_delta
                    CHECK (
                        (movement_kind IN ('RECEIPT', 'ADJUSTMENT_IN', 'SERVICE_CONSUMPTION_REVERSAL') AND quantity_delta > 0)
                        OR
                        (movement_kind IN ('ADJUSTMENT_OUT', 'SERVICE_CONSUMPTION') AND quantity_delta < 0)
                    ),
                ADD CONSTRAINT ck_inventory_movement_reservation_line
                    CHECK (
                        (movement_kind IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL') AND inventory_reservation_line_id IS NOT NULL)
                        OR
                        (movement_kind NOT IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL') AND inventory_reservation_line_id IS NULL)
                    );
            """);
    }
}
