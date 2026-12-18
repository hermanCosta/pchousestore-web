using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261218010000_AlignStockReturnEligibilityWithRefundLifecycle")]
public sealed class AlignStockReturnEligibilityWithRefundLifecycle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION validate_stock_return_header_scope()
            RETURNS trigger LANGUAGE plpgsql AS $return$
            DECLARE
                target_shop_id bigint;
                target_company_id bigint;
                refund_kind text;
                refund_status text;
                refund_sale_id bigint;
                refund_order_id bigint;
            BEGIN
                IF NEW.sale_id IS NOT NULL THEN
                    SELECT shop_id, company_id INTO target_shop_id, target_company_id
                    FROM sale WHERE id = NEW.sale_id FOR UPDATE;
                ELSE
                    SELECT shop_id, company_id INTO target_shop_id, target_company_id
                    FROM service_order WHERE id = NEW.service_order_id FOR UPDATE;
                END IF;

                IF target_shop_id IS DISTINCT FROM NEW.shop_id OR target_company_id IS DISTINCT FROM NEW.company_id THEN
                    RAISE EXCEPTION 'stock_return_target_scope_mismatch' USING ERRCODE = '23503';
                END IF;

                IF NEW.refund_payment_transaction_id IS NOT NULL THEN
                    SELECT kind, status, sale_id, service_order_id
                    INTO refund_kind, refund_status, refund_sale_id, refund_order_id
                    FROM payment_transaction
                    WHERE id = NEW.refund_payment_transaction_id AND company_id = NEW.company_id
                    FOR UPDATE;

                    IF refund_kind IS DISTINCT FROM 'REFUND'
                       OR refund_status IS DISTINCT FROM 'SETTLED'
                       OR refund_sale_id IS DISTINCT FROM NEW.sale_id
                       OR refund_order_id IS DISTINCT FROM NEW.service_order_id THEN
                        RAISE EXCEPTION 'stock_return_refund_target_mismatch'
                            USING ERRCODE = '23514';
                    END IF;
                END IF;

                RETURN NEW;
            END;
            $return$;

            CREATE OR REPLACE FUNCTION validate_stock_return_in_movement()
            RETURNS trigger LANGUAGE plpgsql AS $return$
            DECLARE
                return_line stock_return_line%ROWTYPE;
                return_status text;
                return_refund_payment_transaction_id bigint;
                target_status text;
                consumed_quantity bigint := 0;
                previously_returned bigint := 0;
                settled_refund_exists boolean := false;
            BEGIN
                IF NEW.movement_kind <> 'RETURN_IN' THEN RETURN NEW; END IF;

                SELECT * INTO return_line
                FROM stock_return_line
                WHERE id = NEW.stock_return_line_id
                  AND shop_id = NEW.shop_id
                  AND company_id = NEW.company_id
                  AND product_catalog_item_id = NEW.product_catalog_item_id
                FOR UPDATE;

                IF NOT FOUND OR return_line.inspection_status <> 'INSPECTED'
                   OR return_line.disposition <> 'RESTOCK'
                   OR return_line.quantity_received <> NEW.quantity_delta THEN
                    RAISE EXCEPTION 'stock_return_line_not_eligible_for_restock' USING ERRCODE = '23514';
                END IF;

                SELECT status, refund_payment_transaction_id
                INTO return_status, return_refund_payment_transaction_id
                FROM stock_return
                WHERE id = return_line.stock_return_id
                  AND shop_id = NEW.shop_id
                  AND company_id = NEW.company_id
                FOR UPDATE;

                IF return_status IS NULL THEN
                    RAISE EXCEPTION 'stock_return_header_not_found' USING ERRCODE = '23503';
                END IF;

                IF return_refund_payment_transaction_id IS NOT NULL THEN
                    SELECT EXISTS (
                        SELECT 1
                        FROM payment_transaction
                        WHERE id = return_refund_payment_transaction_id
                          AND company_id = NEW.company_id
                          AND kind = 'REFUND'
                          AND status = 'SETTLED'
                          AND (
                              (return_line.sale_id IS NOT NULL AND sale_id = return_line.sale_id AND service_order_id IS NULL)
                              OR
                              (return_line.service_order_id IS NOT NULL AND service_order_id = return_line.service_order_id AND sale_id IS NULL)
                          )
                    ) INTO settled_refund_exists;
                END IF;

                IF return_line.sale_item_id IS NOT NULL THEN
                    SELECT status INTO target_status
                    FROM sale
                    WHERE id = return_line.sale_id
                      AND shop_id = NEW.shop_id
                      AND company_id = NEW.company_id
                    FOR UPDATE;

                    IF target_status IS DISTINCT FROM 'CANCELLED' AND NOT settled_refund_exists THEN
                        RAISE EXCEPTION 'stock_return_source_not_cancelled_or_refunded'
                            USING ERRCODE = '23514';
                    END IF;

                    PERFORM 1
                    FROM sale_item
                    WHERE id = return_line.sale_item_id
                      AND sale_id = return_line.sale_id
                      AND company_id = NEW.company_id
                    FOR UPDATE;

                    SELECT COALESCE(SUM(-quantity_delta), 0)
                    INTO consumed_quantity
                    FROM inventory_movement
                    WHERE movement_kind = 'SALE_CONSUMPTION'
                      AND sale_item_id = return_line.sale_item_id
                      AND sale_id = return_line.sale_id
                      AND company_id = NEW.company_id;

                    SELECT COALESCE(SUM(m.quantity_delta), 0)
                    INTO previously_returned
                    FROM inventory_movement m
                    JOIN stock_return_line l ON l.id = m.stock_return_line_id
                    WHERE m.movement_kind = 'RETURN_IN'
                      AND l.sale_item_id = return_line.sale_item_id
                      AND l.sale_id = return_line.sale_id
                      AND l.company_id = NEW.company_id;
                ELSE
                    SELECT status INTO target_status
                    FROM service_order
                    WHERE id = return_line.service_order_id
                      AND company_id = NEW.company_id
                    FOR UPDATE;

                    IF target_status IS DISTINCT FROM 'CANCELLED' AND NOT settled_refund_exists THEN
                        RAISE EXCEPTION 'stock_return_source_not_cancelled_or_refunded'
                            USING ERRCODE = '23514';
                    END IF;

                    PERFORM 1
                    FROM service_order_item
                    WHERE id = return_line.service_order_item_id
                      AND service_order_id = return_line.service_order_id
                      AND company_id = NEW.company_id
                    FOR UPDATE;

                    SELECT COALESCE(SUM(-m.quantity_delta), 0)
                    INTO consumed_quantity
                    FROM inventory_movement m
                    JOIN inventory_reservation_line rl ON rl.id = m.inventory_reservation_line_id
                    WHERE m.movement_kind IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL')
                      AND rl.service_order_item_id = return_line.service_order_item_id
                      AND rl.service_order_id = return_line.service_order_id
                      AND rl.company_id = NEW.company_id;

                    SELECT COALESCE(SUM(m.quantity_delta), 0)
                    INTO previously_returned
                    FROM inventory_movement m
                    JOIN stock_return_line l ON l.id = m.stock_return_line_id
                    WHERE m.movement_kind = 'RETURN_IN'
                      AND l.service_order_item_id = return_line.service_order_item_id
                      AND l.service_order_id = return_line.service_order_id
                      AND l.company_id = NEW.company_id;
                END IF;

                IF consumed_quantity - previously_returned < NEW.quantity_delta THEN
                    RAISE EXCEPTION 'stock_return_exceeds_net_consumed_quantity' USING ERRCODE = '23514';
                END IF;

                RETURN NEW;
            END;
            $return$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION IF EXISTS validate_stock_return_in_movement();

            CREATE OR REPLACE FUNCTION validate_stock_return_header_scope()
            RETURNS trigger LANGUAGE plpgsql AS $return$
            DECLARE
                target_shop_id bigint;
                target_company_id bigint;
                refund_kind text;
                refund_sale_id bigint;
                refund_order_id bigint;
            BEGIN
                IF NEW.sale_id IS NOT NULL THEN
                    SELECT shop_id, company_id INTO target_shop_id, target_company_id
                    FROM sale WHERE id = NEW.sale_id FOR UPDATE;
                ELSE
                    SELECT shop_id, company_id INTO target_shop_id, target_company_id
                    FROM service_order WHERE id = NEW.service_order_id FOR UPDATE;
                END IF;
                IF target_shop_id IS DISTINCT FROM NEW.shop_id OR target_company_id IS DISTINCT FROM NEW.company_id THEN
                    RAISE EXCEPTION 'stock_return_target_scope_mismatch' USING ERRCODE = '23503';
                END IF;
                IF NEW.refund_payment_transaction_id IS NOT NULL THEN
                    SELECT kind, sale_id, service_order_id INTO refund_kind, refund_sale_id, refund_order_id
                    FROM payment_transaction WHERE id = NEW.refund_payment_transaction_id;
                    IF refund_kind IS DISTINCT FROM 'REFUND'
                       OR refund_sale_id IS DISTINCT FROM NEW.sale_id
                       OR refund_order_id IS DISTINCT FROM NEW.service_order_id THEN
                        RAISE EXCEPTION 'stock_return_refund_target_mismatch' USING ERRCODE = '23514';
                    END IF;
                END IF;
                RETURN NEW;
            END;
            $return$;

            CREATE FUNCTION validate_stock_return_in_movement()
            RETURNS trigger LANGUAGE plpgsql AS $return$
            DECLARE
                return_line stock_return_line%ROWTYPE;
                return_status text;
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
                SELECT status INTO return_status FROM stock_return
                WHERE id = return_line.stock_return_id AND shop_id = NEW.shop_id AND company_id = NEW.company_id
                FOR UPDATE;
                IF return_status IS NULL THEN RAISE EXCEPTION 'stock_return_header_not_found' USING ERRCODE = '23503'; END IF;
                IF return_line.sale_item_id IS NOT NULL THEN
                    SELECT status INTO target_status FROM sale
                    WHERE id = return_line.sale_id AND shop_id = NEW.shop_id AND company_id = NEW.company_id FOR UPDATE;
                    IF target_status NOT IN ('REFUNDED', 'CANCELLED') THEN
                        RAISE EXCEPTION 'stock_return_source_not_closed' USING ERRCODE = '23514';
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
                    IF target_status NOT IN ('REFUNDED', 'CANCELLED') THEN
                        RAISE EXCEPTION 'stock_return_source_not_closed' USING ERRCODE = '23514';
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
            """);
    }
}
