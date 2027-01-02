using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261217070000_AddStockReturnInventoryMovement")]
public sealed class AddStockReturnInventoryMovement : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE stock_return_line
                ADD CONSTRAINT ak_stock_return_line_scope_product
                UNIQUE (id, shop_id, company_id, product_catalog_item_id);
            ALTER TABLE inventory_movement ADD COLUMN stock_return_line_id bigint NULL;
            ALTER TABLE inventory_movement
                DROP CONSTRAINT ck_inventory_movement_kind_delta,
                ADD CONSTRAINT ck_inventory_movement_kind_delta CHECK (
                    (movement_kind IN ('RECEIPT', 'ADJUSTMENT_IN', 'SERVICE_CONSUMPTION_REVERSAL', 'RETURN_IN') AND quantity_delta > 0) OR
                    (movement_kind IN ('ADJUSTMENT_OUT', 'SERVICE_CONSUMPTION', 'SALE_CONSUMPTION') AND quantity_delta < 0)),
                ADD CONSTRAINT ck_inventory_movement_stock_return_source CHECK (
                    (movement_kind = 'RETURN_IN' AND stock_return_line_id IS NOT NULL) OR
                    (movement_kind <> 'RETURN_IN' AND stock_return_line_id IS NULL)),
                ADD CONSTRAINT fk_inventory_movement_stock_return_line_scope
                    FOREIGN KEY (stock_return_line_id, shop_id, company_id, product_catalog_item_id)
                    REFERENCES stock_return_line (id, shop_id, company_id, product_catalog_item_id) ON DELETE RESTRICT;
            CREATE UNIQUE INDEX uq_inventory_movement_stock_return_line
                ON inventory_movement (stock_return_line_id) WHERE stock_return_line_id IS NOT NULL;
            CREATE FUNCTION validate_stock_return_in_movement()
            RETURNS trigger LANGUAGE plpgsql AS $return$
            DECLARE
                return_line stock_return_line%ROWTYPE;
                return_status text;
                return_refund_payment_transaction_id bigint;
                refund_status text;
                refund_kind text;
                refund_sale_id bigint;
                refund_order_id bigint;
                target_status text;
                consumed_quantity bigint := 0;
                previously_returned bigint := 0;
            BEGIN
                IF NEW.movement_kind <> 'RETURN_IN' THEN RETURN NEW; END IF;
                SELECT * INTO return_line FROM stock_return_line
                WHERE id = NEW.stock_return_line_id AND shop_id = NEW.shop_id
                  AND company_id = NEW.company_id AND product_catalog_item_id = NEW.product_catalog_item_id
                FOR UPDATE;
                IF NOT FOUND OR return_line.inspection_status <> 'INSPECTED'
                   OR return_line.disposition <> 'RESTOCK' OR return_line.quantity_received <> NEW.quantity_delta THEN
                    RAISE EXCEPTION 'stock_return_line_not_eligible_for_restock' USING ERRCODE = '23514';
                END IF;
                SELECT status, refund_payment_transaction_id
                  INTO return_status, return_refund_payment_transaction_id
                  FROM stock_return
                 WHERE id = return_line.stock_return_id AND shop_id = NEW.shop_id AND company_id = NEW.company_id
                 FOR UPDATE;
                IF return_status IS NULL THEN RAISE EXCEPTION 'stock_return_header_not_found' USING ERRCODE = '23503'; END IF;

                IF return_line.sale_item_id IS NOT NULL THEN
                    SELECT status INTO target_status FROM sale
                    WHERE id = return_line.sale_id AND shop_id = NEW.shop_id AND company_id = NEW.company_id FOR UPDATE;
                    IF return_refund_payment_transaction_id IS NOT NULL THEN
                        SELECT status, kind, sale_id, service_order_id
                          INTO refund_status, refund_kind, refund_sale_id, refund_order_id
                          FROM payment_transaction
                         WHERE id = return_refund_payment_transaction_id AND company_id = NEW.company_id
                         FOR SHARE;
                    END IF;
                    IF NOT (
                        (target_status = 'CANCELLED' AND return_refund_payment_transaction_id IS NULL) OR
                        (target_status = 'DELIVERED' AND refund_status = 'SETTLED' AND refund_kind = 'REFUND'
                         AND refund_sale_id = return_line.sale_id AND refund_order_id IS NULL)
                    ) THEN
                        RAISE EXCEPTION 'stock_return_source_not_closed_or_refunded' USING ERRCODE = '23514';
                    END IF;
                    PERFORM 1 FROM sale_item WHERE id = return_line.sale_item_id AND sale_id = return_line.sale_id
                        AND company_id = NEW.company_id FOR UPDATE;
                    SELECT COALESCE(SUM(-quantity_delta), 0) INTO consumed_quantity FROM inventory_movement
                    WHERE movement_kind = 'SALE_CONSUMPTION' AND sale_item_id = return_line.sale_item_id
                        AND sale_id = return_line.sale_id AND company_id = NEW.company_id;
                    SELECT COALESCE(SUM(m.quantity_delta), 0) INTO previously_returned
                    FROM inventory_movement m JOIN stock_return_line l ON l.id = m.stock_return_line_id
                    WHERE m.movement_kind = 'RETURN_IN' AND l.sale_item_id = return_line.sale_item_id
                        AND l.sale_id = return_line.sale_id AND l.company_id = NEW.company_id;
                ELSE
                    SELECT status INTO target_status FROM service_order
                    WHERE id = return_line.service_order_id AND company_id = NEW.company_id FOR UPDATE;
                    IF return_refund_payment_transaction_id IS NOT NULL THEN
                        SELECT status, kind, sale_id, service_order_id
                          INTO refund_status, refund_kind, refund_sale_id, refund_order_id
                          FROM payment_transaction
                         WHERE id = return_refund_payment_transaction_id AND company_id = NEW.company_id
                         FOR SHARE;
                    END IF;
                    IF NOT (
                        (target_status = 'CANCELLED' AND return_refund_payment_transaction_id IS NULL) OR
                        (target_status IN ('NOT_FIXED', 'PICKED') AND refund_status = 'SETTLED'
                         AND refund_kind = 'REFUND' AND refund_sale_id IS NULL
                         AND refund_order_id = return_line.service_order_id)
                    ) THEN
                        RAISE EXCEPTION 'stock_return_source_not_closed_or_refunded' USING ERRCODE = '23514';
                    END IF;
                    PERFORM 1 FROM service_order_item WHERE id = return_line.service_order_item_id
                        AND service_order_id = return_line.service_order_id AND company_id = NEW.company_id FOR UPDATE;
                    SELECT COALESCE(SUM(-m.quantity_delta), 0) INTO consumed_quantity
                    FROM inventory_movement m JOIN inventory_reservation_line rl ON rl.id = m.inventory_reservation_line_id
                    WHERE m.movement_kind IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL')
                        AND rl.service_order_item_id = return_line.service_order_item_id
                        AND rl.service_order_id = return_line.service_order_id AND rl.company_id = NEW.company_id;
                    SELECT COALESCE(SUM(m.quantity_delta), 0) INTO previously_returned
                    FROM inventory_movement m JOIN stock_return_line l ON l.id = m.stock_return_line_id
                    WHERE m.movement_kind = 'RETURN_IN' AND l.service_order_item_id = return_line.service_order_item_id
                        AND l.service_order_id = return_line.service_order_id AND l.company_id = NEW.company_id;
                END IF;
                IF consumed_quantity - previously_returned < NEW.quantity_delta THEN
                    RAISE EXCEPTION 'stock_return_exceeds_net_consumed_quantity' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $return$;
            CREATE TRIGGER trg_inventory_movement_validate_stock_return_in
                BEFORE INSERT ON inventory_movement
                FOR EACH ROW EXECUTE FUNCTION validate_stock_return_in_movement();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $block$
            BEGIN
                IF EXISTS (SELECT 1 FROM inventory_movement WHERE stock_return_line_id IS NOT NULL) THEN
                    RAISE EXCEPTION 'Cannot remove StockReturn movement references while RETURN_IN movements exist.';
                END IF;
            END;
            $block$;
            DROP TRIGGER IF EXISTS trg_inventory_movement_validate_stock_return_in ON inventory_movement;
            DROP FUNCTION IF EXISTS validate_stock_return_in_movement();
            DROP INDEX IF EXISTS uq_inventory_movement_stock_return_line;
            ALTER TABLE inventory_movement DROP CONSTRAINT IF EXISTS fk_inventory_movement_stock_return_line_scope,
                DROP CONSTRAINT IF EXISTS ck_inventory_movement_stock_return_source, DROP COLUMN IF EXISTS stock_return_line_id;
            ALTER TABLE inventory_movement DROP CONSTRAINT ck_inventory_movement_kind_delta,
                ADD CONSTRAINT ck_inventory_movement_kind_delta CHECK (
                    (movement_kind IN ('RECEIPT', 'ADJUSTMENT_IN', 'SERVICE_CONSUMPTION_REVERSAL') AND quantity_delta > 0) OR
                    (movement_kind IN ('ADJUSTMENT_OUT', 'SERVICE_CONSUMPTION', 'SALE_CONSUMPTION') AND quantity_delta < 0));
            ALTER TABLE stock_return_line DROP CONSTRAINT IF EXISTS ak_stock_return_line_scope_product;
            """);
    }
}
