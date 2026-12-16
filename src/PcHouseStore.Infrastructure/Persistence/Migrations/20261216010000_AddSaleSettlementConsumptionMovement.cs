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

        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION assert_inventory_reservation_consumption()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                target_line_id bigint;
                consumed_quantity integer;
                reversed_quantity integer;
                movement_consumed bigint;
                movement_reversed bigint;
            BEGIN
                IF TG_TABLE_NAME = 'inventory_reservation_line' THEN
                    target_line_id := NEW.id;
                ELSE
                    target_line_id := NEW.inventory_reservation_line_id;
                END IF;

                IF target_line_id IS NULL THEN
                    RETURN NULL;
                END IF;

                SELECT quantity_consumed, quantity_reversed
                  INTO consumed_quantity, reversed_quantity
                  FROM inventory_reservation_line
                 WHERE id = target_line_id;

                IF NOT FOUND THEN
                    RETURN NULL;
                END IF;

                SELECT COALESCE(SUM(-quantity_delta::bigint)
                                    FILTER (WHERE movement_kind IN ('SERVICE_CONSUMPTION', 'SALE_CONSUMPTION')), 0),
                       COALESCE(SUM(quantity_delta::bigint)
                                    FILTER (WHERE movement_kind = 'SERVICE_CONSUMPTION_REVERSAL'), 0)
                  INTO movement_consumed, movement_reversed
                  FROM inventory_movement
                 WHERE inventory_reservation_line_id = target_line_id;

                IF consumed_quantity::bigint <> movement_consumed OR
                   reversed_quantity::bigint <> movement_reversed THEN
                    RAISE EXCEPTION
                        'Reservation line % consumption/reversal counters (%, %) do not match movement ledger (%, %).',
                        target_line_id, consumed_quantity, reversed_quantity, movement_consumed, movement_reversed
                        USING ERRCODE = '23514',
                              CONSTRAINT = 'ck_inventory_reservation_consumption_ledger';
                END IF;

                RETURN NULL;
            END;
            $function$;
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
