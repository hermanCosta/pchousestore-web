using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20270102090000_AddSerializedUnitReservations")]
public partial class AddSerializedUnitReservations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_inventory_movement_reservation_line_scope",
            table: "inventory_movement");
        migrationBuilder.DropUniqueConstraint(
            name: "ak_inventory_reservation_line_inventory_scope",
            table: "inventory_reservation_line");
        migrationBuilder.AddUniqueConstraint(
            name: "ak_inventory_reservation_line_movement_scope",
            table: "inventory_reservation_line",
            columns: new[] { "id", "shop_id", "company_id", "product_catalog_item_id" });
        migrationBuilder.AddForeignKey(
            name: "FK_inventory_movement_reservation_line_scope",
            table: "inventory_movement",
            columns: new[] { "inventory_reservation_line_id", "shop_id", "company_id", "product_catalog_item_id" },
            principalTable: "inventory_reservation_line",
            principalColumns: new[] { "id", "shop_id", "company_id", "product_catalog_item_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AlterColumn<long>(
            name: "shop_inventory_id",
            table: "inventory_reservation_line",
            type: "bigint",
            nullable: true,
            oldClrType: typeof(long),
            oldType: "bigint");

        migrationBuilder.AddColumn<long>(
            name: "refurbished_unit_id",
            table: "inventory_reservation_line",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_reservation_line_stock_target",
            table: "inventory_reservation_line",
            sql: "(shop_inventory_id IS NOT NULL AND refurbished_unit_id IS NULL) OR (shop_inventory_id IS NULL AND refurbished_unit_id IS NOT NULL)");

        migrationBuilder.AddForeignKey(
            name: "FK_inventory_reservation_line_refurbished_unit",
            table: "inventory_reservation_line",
            columns: new[] { "refurbished_unit_id", "company_id", "product_catalog_item_id" },
            principalTable: "refurbished_unit",
            principalColumns: new[] { "id", "company_id", "product_catalog_item_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_line_refurbished_unit",
            table: "inventory_reservation_line",
            columns: new[] { "refurbished_unit_id", "company_id" },
            filter: "refurbished_unit_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "uq_inventory_reservation_line_active_refurbished_unit",
            table: "inventory_reservation_line",
            columns: new[] { "refurbished_unit_id", "company_id" },
            unique: true,
            filter: "refurbished_unit_id IS NOT NULL AND (quantity_reserved - quantity_consumed + quantity_reversed - quantity_released) > 0");

        migrationBuilder.Sql("""
CREATE OR REPLACE FUNCTION maintain_inventory_reservation_line()
RETURNS trigger
LANGUAGE plpgsql
AS $function$
DECLARE
    current_on_hand integer;
    current_reserved integer;
    source_item_quantity integer;
    source_item_removed_at timestamptz;
    source_item_kind varchar(16);
    source_sale_status varchar(16);
    source_refurbished_unit_id bigint;
    unit_status varchar(24);
    unit_shop_id bigint;
    header_service_order_id bigint;
    header_sale_id bigint;
    committed_item_quantity bigint;
    active_delta bigint;
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'InventoryReservationLine records cannot be deleted.'
            USING ERRCODE = '55000';
    ELSIF TG_OP = 'INSERT' THEN
        IF NEW.quantity_consumed <> 0 OR NEW.quantity_reversed <> 0 OR NEW.quantity_released <> 0 THEN
            RAISE EXCEPTION 'New reservation lines must start with zero consumed, reversed and released quantities.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_initial_state';
        END IF;

        SELECT service_order_id, sale_id
          INTO header_service_order_id, header_sale_id
          FROM inventory_reservation
         WHERE id = NEW.reservation_id
           AND shop_id = NEW.shop_id
           AND company_id = NEW.company_id
         FOR SHARE;

        IF NOT FOUND OR
           header_service_order_id IS DISTINCT FROM NEW.service_order_id OR
           header_sale_id IS DISTINCT FROM NEW.sale_id THEN
            RAISE EXCEPTION 'Reservation line owner must match its reservation header.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_owner_scope';
        END IF;

        IF NEW.service_order_id IS NOT NULL THEN
            SELECT quantity, removed_at, item_type
              INTO source_item_quantity, source_item_removed_at, source_item_kind
              FROM service_order_item
             WHERE id = NEW.service_order_item_id
               AND service_order_id = NEW.service_order_id
               AND company_id = NEW.company_id
               AND catalog_item_id = NEW.product_catalog_item_id
               AND item_type = NEW.source_item_type
             FOR UPDATE;
        ELSE
            SELECT status
              INTO source_sale_status
              FROM sale
             WHERE id = NEW.sale_id
               AND shop_id = NEW.shop_id
               AND company_id = NEW.company_id
             FOR SHARE;

            IF NOT FOUND OR source_sale_status <> 'OPEN' THEN
                RAISE EXCEPTION 'Sale reservations require an active Sale in the current Shop.'
                    USING ERRCODE = '23514',
                          CONSTRAINT = 'ck_inventory_reservation_line_source_active';
            END IF;

            SELECT quantity, item_kind_snapshot, refurbished_unit_id
              INTO source_item_quantity, source_item_kind, source_refurbished_unit_id
              FROM sale_item
             WHERE id = NEW.sale_item_id
               AND sale_id = NEW.sale_id
               AND company_id = NEW.company_id
               AND catalog_item_id = NEW.product_catalog_item_id
               AND item_kind_snapshot = NEW.source_item_type
             FOR UPDATE;
            source_item_removed_at := NULL;
        END IF;

        IF NOT FOUND OR source_item_removed_at IS NOT NULL OR
           source_item_kind <> 'PRODUCT' THEN
            RAISE EXCEPTION 'Reservation source must be an active Product line on an active ServiceOrder or Sale.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_source_active';
        END IF;

        IF NEW.quantity_requested > source_item_quantity THEN
            RAISE EXCEPTION 'Requested reservation quantity exceeds the source item quantity.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_source_quantity';
        END IF;

        IF NEW.service_order_id IS NOT NULL THEN
            SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_released::bigint), 0)
              INTO committed_item_quantity
              FROM inventory_reservation_line
             WHERE service_order_item_id = NEW.service_order_item_id;
        ELSE
            SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_released::bigint), 0)
              INTO committed_item_quantity
              FROM inventory_reservation_line
             WHERE sale_item_id = NEW.sale_item_id;
        END IF;

        IF committed_item_quantity + NEW.quantity_reserved::bigint > source_item_quantity::bigint THEN
            RAISE EXCEPTION 'Committed reserved and consumed quantity exceeds the source item quantity.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_source_quantity';
        END IF;

        IF NEW.refurbished_unit_id IS NOT NULL THEN
            IF NEW.sale_item_id IS NULL OR
               source_refurbished_unit_id IS DISTINCT FROM NEW.refurbished_unit_id OR
               NEW.quantity_requested <> 1 OR NEW.quantity_reserved <> 1 THEN
                RAISE EXCEPTION 'Serialized reservations must reference the exact SaleItem unit with quantity one.'
                    USING ERRCODE = '23514',
                          CONSTRAINT = 'ck_inventory_reservation_line_refurbished_unit_source';
            END IF;

            SELECT status, current_shop_id
              INTO unit_status, unit_shop_id
              FROM refurbished_unit
             WHERE id = NEW.refurbished_unit_id
               AND company_id = NEW.company_id
               AND product_catalog_item_id = NEW.product_catalog_item_id
             FOR UPDATE;
            IF NOT FOUND OR unit_status <> 'AVAILABLE' OR unit_shop_id <> NEW.shop_id THEN
                RAISE EXCEPTION 'The exact refurbished unit is not available at the reservation Shop.'
                    USING ERRCODE = '23514',
                          CONSTRAINT = 'ck_inventory_reservation_line_refurbished_unit_available';
            END IF;
            UPDATE refurbished_unit
               SET status = 'RESERVED',
                   updated_at = clock_timestamp(),
                   version = version + 1
             WHERE id = NEW.refurbished_unit_id
               AND company_id = NEW.company_id;
            RETURN NEW;
        END IF;

        IF NEW.shop_inventory_id IS NULL THEN
            RAISE EXCEPTION 'Quantity-tracked reservations require a ShopInventory target.'
                USING ERRCODE = '23514';
        END IF;

        SELECT quantity_on_hand, quantity_reserved
          INTO current_on_hand, current_reserved
          FROM shop_inventory
         WHERE id = NEW.shop_inventory_id
           AND shop_id = NEW.shop_id
           AND company_id = NEW.company_id
           AND product_catalog_item_id = NEW.product_catalog_item_id
         FOR UPDATE;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'The reservation inventory target does not exist.'
                USING ERRCODE = '23503';
        END IF;

        IF NEW.quantity_reserved::bigint >
           GREATEST(current_on_hand::bigint - current_reserved::bigint, 0) THEN
            RAISE EXCEPTION 'The reservation exceeds currently available stock.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_available';
        END IF;

        UPDATE shop_inventory
           SET quantity_reserved = quantity_reserved + NEW.quantity_reserved
         WHERE id = NEW.shop_inventory_id;
        RETURN NEW;
    END IF;

    IF ROW(NEW.id, NEW.company_id, NEW.shop_id, NEW.service_order_id, NEW.sale_id,
           NEW.reservation_id, NEW.service_order_item_id, NEW.sale_item_id, NEW.product_catalog_item_id,
           NEW.shop_inventory_id, NEW.refurbished_unit_id, NEW.source_item_type,
           NEW.quantity_requested, NEW.quantity_reserved)
       IS DISTINCT FROM
       ROW(OLD.id, OLD.company_id, OLD.shop_id, OLD.service_order_id, OLD.sale_id,
           OLD.reservation_id, OLD.service_order_item_id, OLD.sale_item_id, OLD.product_catalog_item_id,
           OLD.shop_inventory_id, OLD.refurbished_unit_id, OLD.source_item_type,
           OLD.quantity_requested, OLD.quantity_reserved) THEN
        RAISE EXCEPTION 'InventoryReservationLine source, target and reserved quantities are immutable.'
            USING ERRCODE = '55000';
    END IF;

    IF NEW.quantity_consumed < OLD.quantity_consumed OR
       NEW.quantity_reversed < OLD.quantity_reversed OR
       NEW.quantity_released < OLD.quantity_released OR
       NEW.quantity_reversed > NEW.quantity_consumed OR
       (NEW.quantity_consumed::bigint - NEW.quantity_reversed::bigint) + NEW.quantity_released::bigint >
           NEW.quantity_reserved::bigint THEN
        RAISE EXCEPTION 'Consumed, reversed and released quantities must be monotonic and within the reserved quantity.'
            USING ERRCODE = '23514',
                  CONSTRAINT = 'ck_inventory_reservation_line_quantities';
    END IF;

    active_delta :=
        (NEW.quantity_reserved::bigint - NEW.quantity_consumed::bigint +
         NEW.quantity_reversed::bigint - NEW.quantity_released::bigint) -
        (OLD.quantity_reserved::bigint - OLD.quantity_consumed::bigint +
         OLD.quantity_reversed::bigint - OLD.quantity_released::bigint);

    IF active_delta <> 0 AND NEW.refurbished_unit_id IS NOT NULL THEN
        SELECT status, current_shop_id
          INTO unit_status, unit_shop_id
          FROM refurbished_unit
         WHERE id = NEW.refurbished_unit_id
           AND company_id = NEW.company_id
           AND product_catalog_item_id = NEW.product_catalog_item_id
         FOR UPDATE;
        IF NOT FOUND OR unit_status <> 'RESERVED' OR unit_shop_id <> NEW.shop_id THEN
            RAISE EXCEPTION 'The exact refurbished unit is no longer in its expected RESERVED state.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_refurbished_unit_state';
        END IF;
        IF NEW.quantity_reversed > OLD.quantity_reversed THEN
            RAISE EXCEPTION 'A serialized refurbished unit cannot be returned to AVAILABLE by reversing a reservation consumption; use the physical StockReturn workflow.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_refurbished_unit_return';
        ELSIF NEW.quantity_consumed > OLD.quantity_consumed THEN
            UPDATE refurbished_unit
               SET status = 'SOLD',
                   current_shop_id = NULL,
                   updated_at = clock_timestamp(),
                   version = version + 1
             WHERE id = NEW.refurbished_unit_id
               AND company_id = NEW.company_id;
        ELSE
            UPDATE refurbished_unit
               SET status = 'AVAILABLE',
                   updated_at = clock_timestamp(),
                   version = version + 1
             WHERE id = NEW.refurbished_unit_id
               AND company_id = NEW.company_id;
        END IF;
    ELSIF active_delta <> 0 THEN
        PERFORM 1
          FROM shop_inventory
         WHERE id = NEW.shop_inventory_id
           AND shop_id = NEW.shop_id
           AND company_id = NEW.company_id
           AND product_catalog_item_id = NEW.product_catalog_item_id
         FOR UPDATE;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'The reservation inventory target does not exist.'
                USING ERRCODE = '23503';
        END IF;

        UPDATE shop_inventory
           SET quantity_reserved = quantity_reserved + active_delta::integer
         WHERE id = NEW.shop_inventory_id;
    END IF;

    RETURN NEW;
END;
$function$;
""");
        migrationBuilder.Sql("""
CREATE OR REPLACE FUNCTION refresh_inventory_reservation_status()
RETURNS trigger
LANGUAGE plpgsql
AS $function$
DECLARE
    target_reservation_id bigint;
    has_active boolean;
    has_consumed boolean;
BEGIN
    target_reservation_id := CASE WHEN TG_OP = 'DELETE' THEN OLD.reservation_id ELSE NEW.reservation_id END;

    SELECT
        COALESCE(BOOL_OR(quantity_reserved - quantity_consumed + quantity_reversed - quantity_released > 0), false),
        COALESCE(BOOL_OR(quantity_consumed - quantity_reversed > 0), false)
      INTO has_active, has_consumed
      FROM inventory_reservation_line
     WHERE reservation_id = target_reservation_id;

    UPDATE inventory_reservation
       SET status = CASE
           WHEN has_active AND has_consumed THEN 'PARTIALLY_CONSUMED'
           WHEN has_active THEN 'ACTIVE'
           WHEN has_consumed THEN 'CONSUMED'
           ELSE 'RELEASED'
       END
     WHERE id = target_reservation_id;

    RETURN NULL;
END;
$function$;

CREATE TRIGGER trg_inventory_reservation_status_after_line_change
AFTER INSERT OR UPDATE OF quantity_consumed, quantity_reversed, quantity_released
ON inventory_reservation_line
FOR EACH ROW
EXECUTE FUNCTION refresh_inventory_reservation_status();

WITH line_state AS (
    SELECT
        reservation_id,
        COALESCE(BOOL_OR(
            quantity_reserved - quantity_consumed + quantity_reversed - quantity_released > 0
        ), false) AS has_active,
        COALESCE(BOOL_OR(quantity_consumed - quantity_reversed > 0), false) AS has_consumed
    FROM inventory_reservation_line
    GROUP BY reservation_id
),
reservation_state AS (
    SELECT
        reservation.id,
        COALESCE(line_state.has_active, false) AS has_active,
        COALESCE(line_state.has_consumed, false) AS has_consumed
    FROM inventory_reservation reservation
    LEFT JOIN line_state ON line_state.reservation_id = reservation.id
)
UPDATE inventory_reservation reservation
   SET status = CASE
       WHEN reservation_state.has_active AND reservation_state.has_consumed THEN 'PARTIALLY_CONSUMED'
       WHEN reservation_state.has_active THEN 'ACTIVE'
       WHEN reservation_state.has_consumed THEN 'CONSUMED'
       ELSE 'RELEASED'
   END
  FROM reservation_state
 WHERE reservation_state.id = reservation.id
   AND reservation.status IS DISTINCT FROM CASE
       WHEN reservation_state.has_active AND reservation_state.has_consumed THEN 'PARTIALLY_CONSUMED'
       WHEN reservation_state.has_active THEN 'ACTIVE'
       WHEN reservation_state.has_consumed THEN 'CONSUMED'
       ELSE 'RELEASED'
   END;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS trg_inventory_reservation_status_after_line_change
                ON inventory_reservation_line;
            DROP FUNCTION IF EXISTS refresh_inventory_reservation_status();
            """);
        migrationBuilder.Sql("""
            DO $
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM inventory_reservation_line
                    WHERE refurbished_unit_id IS NOT NULL
                ) THEN
                    RAISE EXCEPTION 'Cannot remove serialized-unit reservation support while reservation history exists.';
                END IF;
            END $$;
            """);
        migrationBuilder.Sql("""
CREATE OR REPLACE FUNCTION maintain_inventory_reservation_line()
RETURNS trigger
LANGUAGE plpgsql
AS $function$
DECLARE
    current_on_hand integer;
    current_reserved integer;
    source_item_quantity integer;
    source_item_removed_at timestamptz;
    source_item_kind varchar(16);
    source_sale_status varchar(16);
    header_service_order_id bigint;
    header_sale_id bigint;
    committed_item_quantity bigint;
    active_delta bigint;
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'InventoryReservationLine records cannot be deleted.'
            USING ERRCODE = '55000';
    ELSIF TG_OP = 'INSERT' THEN
        IF NEW.quantity_consumed <> 0 OR NEW.quantity_reversed <> 0 OR NEW.quantity_released <> 0 THEN
            RAISE EXCEPTION 'New reservation lines must start with zero consumed, reversed and released quantities.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_initial_state';
        END IF;

        SELECT service_order_id, sale_id
          INTO header_service_order_id, header_sale_id
          FROM inventory_reservation
         WHERE id = NEW.reservation_id
           AND shop_id = NEW.shop_id
           AND company_id = NEW.company_id
         FOR SHARE;

        IF NOT FOUND OR
           header_service_order_id IS DISTINCT FROM NEW.service_order_id OR
           header_sale_id IS DISTINCT FROM NEW.sale_id THEN
            RAISE EXCEPTION 'Reservation line owner must match its reservation header.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_owner_scope';
        END IF;

        IF NEW.service_order_id IS NOT NULL THEN
            SELECT quantity, removed_at, item_type
              INTO source_item_quantity, source_item_removed_at, source_item_kind
              FROM service_order_item
             WHERE id = NEW.service_order_item_id
               AND service_order_id = NEW.service_order_id
               AND company_id = NEW.company_id
               AND catalog_item_id = NEW.product_catalog_item_id
               AND item_type = NEW.source_item_type
             FOR UPDATE;
        ELSE
            SELECT status
              INTO source_sale_status
              FROM sale
             WHERE id = NEW.sale_id
               AND shop_id = NEW.shop_id
               AND company_id = NEW.company_id
             FOR SHARE;

            IF NOT FOUND OR source_sale_status <> 'OPEN' THEN
                RAISE EXCEPTION 'Sale reservations require an active Sale in the current Shop.'
                    USING ERRCODE = '23514',
                          CONSTRAINT = 'ck_inventory_reservation_line_source_active';
            END IF;

            SELECT quantity, item_kind_snapshot
              INTO source_item_quantity, source_item_kind
              FROM sale_item
             WHERE id = NEW.sale_item_id
               AND sale_id = NEW.sale_id
               AND company_id = NEW.company_id
               AND catalog_item_id = NEW.product_catalog_item_id
               AND item_kind_snapshot = NEW.source_item_type
             FOR UPDATE;
            source_item_removed_at := NULL;
        END IF;

        IF NOT FOUND OR source_item_removed_at IS NOT NULL OR
           source_item_kind <> 'PRODUCT' THEN
            RAISE EXCEPTION 'Reservation source must be an active Product line on an active ServiceOrder or Sale.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_source_active';
        END IF;

        IF NEW.quantity_requested > source_item_quantity THEN
            RAISE EXCEPTION 'Requested reservation quantity exceeds the source item quantity.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_source_quantity';
        END IF;

        IF NEW.service_order_id IS NOT NULL THEN
            SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_released::bigint), 0)
              INTO committed_item_quantity
              FROM inventory_reservation_line
             WHERE service_order_item_id = NEW.service_order_item_id;
        ELSE
            SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_released::bigint), 0)
              INTO committed_item_quantity
              FROM inventory_reservation_line
             WHERE sale_item_id = NEW.sale_item_id;
        END IF;

        IF committed_item_quantity + NEW.quantity_reserved::bigint > source_item_quantity::bigint THEN
            RAISE EXCEPTION 'Committed reserved and consumed quantity exceeds the source item quantity.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_source_quantity';
        END IF;

        SELECT quantity_on_hand, quantity_reserved
          INTO current_on_hand, current_reserved
          FROM shop_inventory
         WHERE id = NEW.shop_inventory_id
           AND shop_id = NEW.shop_id
           AND company_id = NEW.company_id
           AND product_catalog_item_id = NEW.product_catalog_item_id
         FOR UPDATE;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'The reservation inventory target does not exist.'
                USING ERRCODE = '23503';
        END IF;

        IF NEW.quantity_reserved::bigint >
           GREATEST(current_on_hand::bigint - current_reserved::bigint, 0) THEN
            RAISE EXCEPTION 'The reservation exceeds currently available stock.'
                USING ERRCODE = '23514',
                      CONSTRAINT = 'ck_inventory_reservation_line_available';
        END IF;

        UPDATE shop_inventory
           SET quantity_reserved = quantity_reserved + NEW.quantity_reserved
         WHERE id = NEW.shop_inventory_id;
        RETURN NEW;
    END IF;

    IF ROW(NEW.id, NEW.company_id, NEW.shop_id, NEW.service_order_id, NEW.sale_id,
           NEW.reservation_id, NEW.service_order_item_id, NEW.sale_item_id, NEW.product_catalog_item_id,
           NEW.shop_inventory_id, NEW.source_item_type, NEW.quantity_requested, NEW.quantity_reserved)
       IS DISTINCT FROM
       ROW(OLD.id, OLD.company_id, OLD.shop_id, OLD.service_order_id, OLD.sale_id,
           OLD.reservation_id, OLD.service_order_item_id, OLD.sale_item_id, OLD.product_catalog_item_id,
           OLD.shop_inventory_id, OLD.source_item_type, OLD.quantity_requested, OLD.quantity_reserved) THEN
        RAISE EXCEPTION 'InventoryReservationLine source, target and reserved quantities are immutable.'
            USING ERRCODE = '55000';
    END IF;

    IF NEW.quantity_consumed < OLD.quantity_consumed OR
       NEW.quantity_reversed < OLD.quantity_reversed OR
       NEW.quantity_released < OLD.quantity_released OR
       NEW.quantity_reversed > NEW.quantity_consumed OR
       (NEW.quantity_consumed::bigint - NEW.quantity_reversed::bigint) + NEW.quantity_released::bigint >
           NEW.quantity_reserved::bigint THEN
        RAISE EXCEPTION 'Consumed, reversed and released quantities must be monotonic and within the reserved quantity.'
            USING ERRCODE = '23514',
                  CONSTRAINT = 'ck_inventory_reservation_line_quantities';
    END IF;

    active_delta :=
        (NEW.quantity_reserved::bigint - NEW.quantity_consumed::bigint +
         NEW.quantity_reversed::bigint - NEW.quantity_released::bigint) -
        (OLD.quantity_reserved::bigint - OLD.quantity_consumed::bigint +
         OLD.quantity_reversed::bigint - OLD.quantity_released::bigint);

    IF active_delta <> 0 THEN
        PERFORM 1
          FROM shop_inventory
         WHERE id = NEW.shop_inventory_id
           AND shop_id = NEW.shop_id
           AND company_id = NEW.company_id
           AND product_catalog_item_id = NEW.product_catalog_item_id
         FOR UPDATE;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'The reservation inventory target does not exist.'
                USING ERRCODE = '23503';
        END IF;

        UPDATE shop_inventory
           SET quantity_reserved = quantity_reserved + active_delta::integer
         WHERE id = NEW.shop_inventory_id;
    END IF;

    RETURN NEW;
END;
$function$;
            """);
        migrationBuilder.DropForeignKey(
            name: "FK_inventory_movement_reservation_line_scope",
            table: "inventory_movement");
        migrationBuilder.DropUniqueConstraint(
            name: "ak_inventory_reservation_line_movement_scope",
            table: "inventory_reservation_line");
        migrationBuilder.AddUniqueConstraint(
            name: "ak_inventory_reservation_line_inventory_scope",
            table: "inventory_reservation_line",
            columns: new[] { "id", "shop_inventory_id", "shop_id", "company_id", "product_catalog_item_id" });
        migrationBuilder.AddForeignKey(
            name: "FK_inventory_movement_reservation_line_scope",
            table: "inventory_movement",
            columns: new[] { "inventory_reservation_line_id", "shop_inventory_id", "shop_id", "company_id", "product_catalog_item_id" },
            principalTable: "inventory_reservation_line",
            principalColumns: new[] { "id", "shop_inventory_id", "shop_id", "company_id", "product_catalog_item_id" },
            onDelete: ReferentialAction.Restrict);
        migrationBuilder.DropForeignKey(
            name: "FK_inventory_reservation_line_refurbished_unit",
            table: "inventory_reservation_line");
        migrationBuilder.DropIndex(
            name: "uq_inventory_reservation_line_active_refurbished_unit",
            table: "inventory_reservation_line");
        migrationBuilder.DropIndex(
            name: "ix_inventory_reservation_line_refurbished_unit",
            table: "inventory_reservation_line");
        migrationBuilder.DropCheckConstraint(
            name: "ck_inventory_reservation_line_stock_target",
            table: "inventory_reservation_line");
        migrationBuilder.DropColumn(
            name: "refurbished_unit_id",
            table: "inventory_reservation_line");
        migrationBuilder.AlterColumn<long>(
            name: "shop_inventory_id",
            table: "inventory_reservation_line",
            type: "bigint",
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint",
            oldNullable: true);
    }
}
