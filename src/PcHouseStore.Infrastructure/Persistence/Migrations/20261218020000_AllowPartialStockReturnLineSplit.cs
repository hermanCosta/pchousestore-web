using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261218020000_AllowPartialStockReturnLineSplit")]
public sealed class AllowPartialStockReturnLineSplit : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION guard_stock_return_line_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $return$
            DECLARE
                sibling_count bigint;
                sibling_quantity bigint;
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'stock_return_line_is_immutable' USING ERRCODE = '55000';
                END IF;

                IF ROW(NEW.id, NEW.company_id, NEW.shop_id, NEW.stock_return_id, NEW.sale_id, NEW.service_order_id,
                       NEW.sale_item_id, NEW.service_order_item_id, NEW.product_catalog_item_id, NEW.source_item_type,
                       NEW.notes)
                   IS DISTINCT FROM ROW(OLD.id, OLD.company_id, OLD.shop_id, OLD.stock_return_id, OLD.sale_id, OLD.service_order_id,
                       OLD.sale_item_id, OLD.service_order_item_id, OLD.product_catalog_item_id, OLD.source_item_type,
                       OLD.notes) THEN
                    RAISE EXCEPTION 'stock_return_line_source_is_immutable' USING ERRCODE = '55000';
                END IF;

                IF NEW.quantity_received IS DISTINCT FROM OLD.quantity_received THEN
                    IF current_setting('app.stock_return_line_split', true) IS DISTINCT FROM 'on'
                       OR OLD.inspection_status <> 'PENDING_INSPECTION'
                       OR NEW.inspection_status <> 'PENDING_INSPECTION'
                       OR NEW.quantity_received <= 0
                       OR NEW.quantity_received >= OLD.quantity_received THEN
                        RAISE EXCEPTION 'stock_return_line_source_is_immutable' USING ERRCODE = '55000';
                    END IF;

                    SELECT COUNT(*), COALESCE(SUM(quantity_received), 0)
                    INTO sibling_count, sibling_quantity
                    FROM stock_return_line
                    WHERE id <> OLD.id
                      AND company_id = OLD.company_id
                      AND shop_id = OLD.shop_id
                      AND stock_return_id = OLD.stock_return_id
                      AND sale_id IS NOT DISTINCT FROM OLD.sale_id
                      AND service_order_id IS NOT DISTINCT FROM OLD.service_order_id
                      AND sale_item_id IS NOT DISTINCT FROM OLD.sale_item_id
                      AND service_order_item_id IS NOT DISTINCT FROM OLD.service_order_item_id
                      AND product_catalog_item_id = OLD.product_catalog_item_id
                      AND source_item_type = OLD.source_item_type
                      AND inspection_status = 'PENDING_INSPECTION';

                    IF sibling_count <> 1 OR sibling_quantity + NEW.quantity_received <> OLD.quantity_received THEN
                        RAISE EXCEPTION 'stock_return_line_split_quantity_mismatch' USING ERRCODE = '23514';
                    END IF;
                END IF;

                IF NEW.inspection_status IS DISTINCT FROM OLD.inspection_status AND NOT
                   (OLD.inspection_status = 'PENDING_INSPECTION' AND NEW.inspection_status = 'INSPECTED') THEN
                    RAISE EXCEPTION 'invalid_stock_return_line_inspection_transition' USING ERRCODE = '23514';
                END IF;

                IF OLD.inspection_status = 'INSPECTED' AND
                   ROW(NEW.disposition, NEW.inspected_by_employee_id, NEW.inspected_at)
                   IS DISTINCT FROM ROW(OLD.disposition, OLD.inspected_by_employee_id, OLD.inspected_at) THEN
                    RAISE EXCEPTION 'stock_return_line_inspection_is_immutable' USING ERRCODE = '55000';
                END IF;

                RETURN NEW;
            END;
            $return$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION guard_stock_return_line_mutation()
            RETURNS trigger LANGUAGE plpgsql AS $return$
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'stock_return_line_is_immutable' USING ERRCODE = '55000';
                END IF;
                IF ROW(NEW.id, NEW.company_id, NEW.shop_id, NEW.stock_return_id, NEW.sale_id, NEW.service_order_id,
                       NEW.sale_item_id, NEW.service_order_item_id, NEW.product_catalog_item_id, NEW.source_item_type,
                       NEW.quantity_received, NEW.notes)
                   IS DISTINCT FROM ROW(OLD.id, OLD.company_id, OLD.shop_id, OLD.stock_return_id, OLD.sale_id, OLD.service_order_id,
                       OLD.sale_item_id, OLD.service_order_item_id, OLD.product_catalog_item_id, OLD.source_item_type,
                       OLD.quantity_received, OLD.notes) THEN
                    RAISE EXCEPTION 'stock_return_line_source_is_immutable' USING ERRCODE = '55000';
                END IF;
                IF NEW.inspection_status IS DISTINCT FROM OLD.inspection_status AND NOT
                   (OLD.inspection_status = 'PENDING_INSPECTION' AND NEW.inspection_status = 'INSPECTED') THEN
                    RAISE EXCEPTION 'invalid_stock_return_line_inspection_transition' USING ERRCODE = '23514';
                END IF;
                IF OLD.inspection_status = 'INSPECTED' AND
                   ROW(NEW.disposition, NEW.inspected_by_employee_id, NEW.inspected_at)
                   IS DISTINCT FROM ROW(OLD.disposition, OLD.inspected_by_employee_id, OLD.inspected_at) THEN
                    RAISE EXCEPTION 'stock_return_line_inspection_is_immutable' USING ERRCODE = '55000';
                END IF;
                RETURN NEW;
            END;
            $return$;
            """);
    }
}
