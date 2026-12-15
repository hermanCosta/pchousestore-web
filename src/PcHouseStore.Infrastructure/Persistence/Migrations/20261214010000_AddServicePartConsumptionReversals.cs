using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

public partial class AddServicePartConsumptionReversals : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "quantity_reversed",
            table: "inventory_reservation_line",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.DropCheckConstraint(
            name: "ck_inventory_reservation_line_quantities",
            table: "inventory_reservation_line");
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_reservation_line_quantities",
            table: "inventory_reservation_line",
            sql: "quantity_requested > 0 AND quantity_reserved > 0 AND quantity_reserved <= quantity_requested " +
                 "AND quantity_consumed >= 0 AND quantity_reversed >= 0 AND quantity_released >= 0 " +
                 "AND quantity_reversed <= quantity_consumed " +
                 "AND (quantity_consumed::bigint - quantity_reversed::bigint) + quantity_released::bigint <= quantity_reserved::bigint");

        migrationBuilder.AddColumn<long>(
            name: "reversal_of_inventory_movement_id",
            table: "inventory_movement",
            type: "bigint",
            nullable: true);
        migrationBuilder.AlterColumn<string>(
            name: "movement_kind",
            table: "inventory_movement",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(24)",
            oldMaxLength: 24);

        migrationBuilder.DropCheckConstraint("ck_inventory_movement_kind_delta", "inventory_movement");
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_movement_kind_delta",
            table: "inventory_movement",
            sql: "(movement_kind IN ('RECEIPT', 'ADJUSTMENT_IN', 'SERVICE_CONSUMPTION_REVERSAL') AND quantity_delta > 0) OR " +
                 "(movement_kind IN ('ADJUSTMENT_OUT', 'SERVICE_CONSUMPTION') AND quantity_delta < 0)");
        migrationBuilder.DropCheckConstraint("ck_inventory_movement_reservation_line", "inventory_movement");
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_movement_reservation_line",
            table: "inventory_movement",
            sql: "(movement_kind IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL') AND inventory_reservation_line_id IS NOT NULL) OR " +
                 "(movement_kind NOT IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL') AND inventory_reservation_line_id IS NULL)");
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_movement_reversal_reference",
            table: "inventory_movement",
            sql: "(movement_kind = 'SERVICE_CONSUMPTION_REVERSAL' AND reversal_of_inventory_movement_id IS NOT NULL) OR " +
                 "(movement_kind <> 'SERVICE_CONSUMPTION_REVERSAL' AND reversal_of_inventory_movement_id IS NULL)");
        migrationBuilder.AddForeignKey(
            name: "FK_inventory_movement_reversal_source",
            table: "inventory_movement",
            column: "reversal_of_inventory_movement_id",
            principalTable: "inventory_movement",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
        migrationBuilder.CreateIndex(
            name: "ix_inventory_movement_reversal_source",
            table: "inventory_movement",
            column: "reversal_of_inventory_movement_id",
            filter: "reversal_of_inventory_movement_id IS NOT NULL");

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

                    SELECT quantity, removed_at
                      INTO source_item_quantity, source_item_removed_at
                      FROM service_order_item
                     WHERE id = NEW.service_order_item_id
                       AND service_order_id = NEW.service_order_id
                       AND company_id = NEW.company_id
                       AND catalog_item_id = NEW.product_catalog_item_id
                       AND item_type = NEW.source_item_type
                     FOR UPDATE;

                    IF NOT FOUND OR source_item_removed_at IS NOT NULL THEN
                        RAISE EXCEPTION 'Reservation source must be an active Product line on this ServiceOrder.'
                            USING ERRCODE = '23514',
                                  CONSTRAINT = 'ck_inventory_reservation_line_source_active';
                    END IF;

                    IF NEW.quantity_requested > source_item_quantity THEN
                        RAISE EXCEPTION 'Requested reservation quantity exceeds the ServiceOrderItem quantity.'
                            USING ERRCODE = '23514',
                                  CONSTRAINT = 'ck_inventory_reservation_line_source_quantity';
                    END IF;

                    SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_released::bigint), 0)
                      INTO committed_item_quantity
                      FROM inventory_reservation_line
                     WHERE service_order_item_id = NEW.service_order_item_id;

                    IF committed_item_quantity + NEW.quantity_reserved::bigint > source_item_quantity::bigint THEN
                        RAISE EXCEPTION 'Committed reserved and consumed quantity exceeds the ServiceOrderItem quantity.'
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

                IF ROW(NEW.id, NEW.company_id, NEW.shop_id, NEW.service_order_id,
                       NEW.reservation_id, NEW.service_order_item_id, NEW.product_catalog_item_id,
                       NEW.shop_inventory_id, NEW.source_item_type, NEW.quantity_requested, NEW.quantity_reserved)
                   IS DISTINCT FROM
                   ROW(OLD.id, OLD.company_id, OLD.shop_id, OLD.service_order_id,
                       OLD.reservation_id, OLD.service_order_item_id, OLD.product_catalog_item_id,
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

            CREATE OR REPLACE FUNCTION refresh_inventory_reservation_status()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                target_reservation_id bigint;
                active_quantity bigint;
                consumed_quantity bigint;
                next_status varchar(24);
            BEGIN
                target_reservation_id := NEW.reservation_id;

                SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_consumed::bigint +
                                    quantity_reversed::bigint - quantity_released::bigint), 0),
                       COALESCE(SUM(quantity_consumed::bigint - quantity_reversed::bigint), 0)
                  INTO active_quantity, consumed_quantity
                  FROM inventory_reservation_line
                 WHERE reservation_id = target_reservation_id;

                next_status := CASE
                    WHEN active_quantity > 0 AND consumed_quantity > 0 THEN 'PARTIALLY_CONSUMED'
                    WHEN active_quantity > 0 THEN 'ACTIVE'
                    WHEN consumed_quantity > 0 THEN 'CONSUMED'
                    ELSE 'RELEASED'
                END;

                UPDATE inventory_reservation
                   SET status = next_status
                 WHERE id = target_reservation_id;

                RETURN NULL;
            END;
            $function$;

            CREATE OR REPLACE FUNCTION assert_shop_inventory_reservation_balance()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                target_inventory_id bigint;
                current_reserved integer;
                reservation_balance bigint;
            BEGIN
                IF TG_TABLE_NAME = 'shop_inventory' THEN
                    target_inventory_id := NEW.id;
                ELSE
                    target_inventory_id := NEW.shop_inventory_id;
                END IF;

                SELECT quantity_reserved
                  INTO current_reserved
                  FROM shop_inventory
                 WHERE id = target_inventory_id;

                IF NOT FOUND THEN
                    RETURN NULL;
                END IF;

                SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_consumed::bigint +
                                    quantity_reversed::bigint - quantity_released::bigint), 0)
                  INTO reservation_balance
                  FROM inventory_reservation_line
                 WHERE shop_inventory_id = target_inventory_id;

                IF current_reserved::bigint <> reservation_balance THEN
                    RAISE EXCEPTION
                        'ShopInventory % reserved counter % does not match active reservation lines %.',
                        target_inventory_id, current_reserved, reservation_balance
                        USING ERRCODE = '23514',
                              CONSTRAINT = 'ck_shop_inventory_reservation_balance';
                END IF;

                RETURN NULL;
            END;
            $function$;

            CREATE OR REPLACE FUNCTION assert_inventory_reservation_status()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                target_reservation_id bigint;
                line_count bigint;
                active_quantity bigint;
                consumed_quantity bigint;
                stored_status varchar(24);
                expected_status varchar(24);
            BEGIN
                IF TG_TABLE_NAME = 'inventory_reservation' THEN
                    target_reservation_id := NEW.id;
                ELSE
                    target_reservation_id := NEW.reservation_id;
                END IF;

                SELECT COUNT(*),
                       COALESCE(SUM(quantity_reserved::bigint - quantity_consumed::bigint +
                                    quantity_reversed::bigint - quantity_released::bigint), 0),
                       COALESCE(SUM(quantity_consumed::bigint - quantity_reversed::bigint), 0)
                  INTO line_count, active_quantity, consumed_quantity
                  FROM inventory_reservation_line
                 WHERE reservation_id = target_reservation_id;

                IF line_count = 0 THEN
                    RAISE EXCEPTION 'InventoryReservation must contain at least one line.'
                        USING ERRCODE = '23514',
                              CONSTRAINT = 'ck_inventory_reservation_has_lines';
                END IF;

                expected_status := CASE
                    WHEN active_quantity > 0 AND consumed_quantity > 0 THEN 'PARTIALLY_CONSUMED'
                    WHEN active_quantity > 0 THEN 'ACTIVE'
                    WHEN consumed_quantity > 0 THEN 'CONSUMED'
                    ELSE 'RELEASED'
                END;

                SELECT status INTO stored_status
                  FROM inventory_reservation
                 WHERE id = target_reservation_id;

                IF stored_status IS DISTINCT FROM expected_status THEN
                    RAISE EXCEPTION 'InventoryReservation % status % does not match line state %.',
                        target_reservation_id, stored_status, expected_status
                        USING ERRCODE = '23514',
                              CONSTRAINT = 'ck_inventory_reservation_status_reconciliation';
                END IF;

                RETURN NULL;
            END;
            $function$;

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

                SELECT COALESCE(SUM(-quantity_delta::bigint) FILTER (WHERE movement_kind = 'SERVICE_CONSUMPTION'), 0),
                       COALESCE(SUM(quantity_delta::bigint) FILTER (WHERE movement_kind = 'SERVICE_CONSUMPTION_REVERSAL'), 0)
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

            CREATE OR REPLACE FUNCTION validate_inventory_consumption_reversal()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                original_quantity_delta integer;
                original_line_id bigint;
                original_inventory_id bigint;
                original_shop_id bigint;
                original_company_id bigint;
                original_product_id bigint;
                already_reversed bigint;
            BEGIN
                IF NEW.movement_kind <> 'SERVICE_CONSUMPTION_REVERSAL' THEN
                    IF NEW.reversal_of_inventory_movement_id IS NOT NULL THEN
                        RAISE EXCEPTION 'Only a ServiceOrder consumption reversal can reference an original movement.'
                            USING ERRCODE = '23514',
                                  CONSTRAINT = 'ck_inventory_movement_reversal_reference';
                    END IF;
                    RETURN NEW;
                END IF;

                IF NEW.reversal_of_inventory_movement_id IS NULL OR NEW.quantity_delta <= 0 THEN
                    RAISE EXCEPTION 'A consumption reversal requires a positive quantity and an original movement.'
                        USING ERRCODE = '23514',
                              CONSTRAINT = 'ck_inventory_movement_reversal_reference';
                END IF;

                SELECT quantity_delta, inventory_reservation_line_id, shop_inventory_id,
                       shop_id, company_id, product_catalog_item_id
                  INTO original_quantity_delta, original_line_id, original_inventory_id,
                       original_shop_id, original_company_id, original_product_id
                  FROM inventory_movement
                 WHERE id = NEW.reversal_of_inventory_movement_id
                   AND movement_kind = 'SERVICE_CONSUMPTION'
                 FOR UPDATE;

                IF NOT FOUND OR original_quantity_delta >= 0 OR
                   original_line_id IS DISTINCT FROM NEW.inventory_reservation_line_id OR
                   original_inventory_id IS DISTINCT FROM NEW.shop_inventory_id OR
                   original_shop_id IS DISTINCT FROM NEW.shop_id OR
                   original_company_id IS DISTINCT FROM NEW.company_id OR
                   original_product_id IS DISTINCT FROM NEW.product_catalog_item_id THEN
                    RAISE EXCEPTION 'A consumption reversal must reference a matching original ServiceOrder consumption movement.'
                        USING ERRCODE = '23514',
                              CONSTRAINT = 'ck_inventory_movement_reversal_source_scope';
                END IF;

                SELECT COALESCE(SUM(quantity_delta::bigint), 0)
                  INTO already_reversed
                  FROM inventory_movement
                 WHERE reversal_of_inventory_movement_id = NEW.reversal_of_inventory_movement_id
                   AND movement_kind = 'SERVICE_CONSUMPTION_REVERSAL';

                IF already_reversed + NEW.quantity_delta::bigint > -original_quantity_delta::bigint THEN
                    RAISE EXCEPTION 'Cumulative reversal exceeds the original consumption quantity.'
                        USING ERRCODE = '23514',
                              CONSTRAINT = 'ck_inventory_movement_reversal_quantity';
                END IF;

                RETURN NEW;
            END;
            $function$;

            CREATE TRIGGER trg_inventory_movement_validate_reversal
            BEFORE INSERT ON inventory_movement
            FOR EACH ROW EXECUTE FUNCTION validate_inventory_consumption_reversal();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM inventory_movement WHERE movement_kind = 'SERVICE_CONSUMPTION_REVERSAL') THEN
                    RAISE EXCEPTION 'Cannot revert consumption-reversal schema while reversal movements exist.';
                END IF;
            END $$;

            DROP TRIGGER IF EXISTS trg_inventory_movement_validate_reversal ON inventory_movement;
            DROP FUNCTION IF EXISTS validate_inventory_consumption_reversal();

            CREATE OR REPLACE FUNCTION maintain_inventory_reservation_line()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                current_on_hand integer;
                current_reserved integer;
                source_item_quantity integer;
                source_item_removed_at timestamptz;
                committed_item_quantity bigint;
                active_delta bigint;
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'InventoryReservationLine records cannot be deleted.'
                        USING ERRCODE = '55000';
                ELSIF TG_OP = 'INSERT' THEN
                    IF NEW.quantity_consumed <> 0 OR NEW.quantity_released <> 0 THEN
                        RAISE EXCEPTION 'New reservation lines must start with zero consumed and released quantities.'
                            USING ERRCODE = '23514',
                                  CONSTRAINT = 'ck_inventory_reservation_line_initial_state';
                    END IF;

                    SELECT quantity, removed_at
                      INTO source_item_quantity, source_item_removed_at
                      FROM service_order_item
                     WHERE id = NEW.service_order_item_id
                       AND service_order_id = NEW.service_order_id
                       AND company_id = NEW.company_id
                       AND catalog_item_id = NEW.product_catalog_item_id
                       AND item_type = NEW.source_item_type
                     FOR UPDATE;

                    IF NOT FOUND OR source_item_removed_at IS NOT NULL THEN
                        RAISE EXCEPTION 'Reservation source must be an active Product line on this ServiceOrder.'
                            USING ERRCODE = '23514',
                                  CONSTRAINT = 'ck_inventory_reservation_line_source_active';
                    END IF;

                    IF NEW.quantity_requested > source_item_quantity THEN
                        RAISE EXCEPTION 'Requested reservation quantity exceeds the ServiceOrderItem quantity.'
                            USING ERRCODE = '23514',
                                  CONSTRAINT = 'ck_inventory_reservation_line_source_quantity';
                    END IF;

                    SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_released::bigint), 0)
                      INTO committed_item_quantity
                      FROM inventory_reservation_line
                     WHERE service_order_item_id = NEW.service_order_item_id;

                    IF committed_item_quantity + NEW.quantity_reserved::bigint > source_item_quantity::bigint THEN
                        RAISE EXCEPTION 'Committed reserved and consumed quantity exceeds the ServiceOrderItem quantity.'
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

                IF ROW(NEW.id, NEW.company_id, NEW.shop_id, NEW.service_order_id,
                       NEW.reservation_id, NEW.service_order_item_id, NEW.product_catalog_item_id,
                       NEW.shop_inventory_id, NEW.source_item_type, NEW.quantity_requested, NEW.quantity_reserved)
                   IS DISTINCT FROM
                   ROW(OLD.id, OLD.company_id, OLD.shop_id, OLD.service_order_id,
                       OLD.reservation_id, OLD.service_order_item_id, OLD.product_catalog_item_id,
                       OLD.shop_inventory_id, OLD.source_item_type, OLD.quantity_requested, OLD.quantity_reserved) THEN
                    RAISE EXCEPTION 'InventoryReservationLine source, target and reserved quantities are immutable.'
                        USING ERRCODE = '55000';
                END IF;

                IF NEW.quantity_consumed < OLD.quantity_consumed OR
                   NEW.quantity_released < OLD.quantity_released OR
                   NEW.quantity_consumed::bigint + NEW.quantity_released::bigint > NEW.quantity_reserved::bigint THEN
                    RAISE EXCEPTION 'Consumed and released quantities must be monotonic and within the reserved quantity.'
                        USING ERRCODE = '23514',
                              CONSTRAINT = 'ck_inventory_reservation_line_quantities';
                END IF;

                active_delta :=
                    (NEW.quantity_reserved::bigint - NEW.quantity_consumed::bigint - NEW.quantity_released::bigint) -
                    (OLD.quantity_reserved::bigint - OLD.quantity_consumed::bigint - OLD.quantity_released::bigint);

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

            CREATE OR REPLACE FUNCTION refresh_inventory_reservation_status()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                target_reservation_id bigint;
                active_quantity bigint;
                consumed_quantity bigint;
                next_status varchar(24);
            BEGIN
                target_reservation_id := NEW.reservation_id;
                SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_consumed::bigint - quantity_released::bigint), 0),
                       COALESCE(SUM(quantity_consumed::bigint), 0)
                  INTO active_quantity, consumed_quantity
                  FROM inventory_reservation_line
                 WHERE reservation_id = target_reservation_id;
                next_status := CASE
                    WHEN active_quantity > 0 AND consumed_quantity > 0 THEN 'PARTIALLY_CONSUMED'
                    WHEN active_quantity > 0 THEN 'ACTIVE'
                    WHEN consumed_quantity > 0 THEN 'CONSUMED'
                    ELSE 'RELEASED'
                END;
                UPDATE inventory_reservation SET status = next_status WHERE id = target_reservation_id;
                RETURN NULL;
            END;
            $function$;

            CREATE OR REPLACE FUNCTION assert_shop_inventory_reservation_balance()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                target_inventory_id bigint;
                current_reserved integer;
                reservation_balance bigint;
            BEGIN
                IF TG_TABLE_NAME = 'shop_inventory' THEN
                    target_inventory_id := NEW.id;
                ELSE
                    target_inventory_id := NEW.shop_inventory_id;
                END IF;
                SELECT quantity_reserved INTO current_reserved FROM shop_inventory WHERE id = target_inventory_id;
                IF NOT FOUND THEN RETURN NULL; END IF;
                SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_consumed::bigint - quantity_released::bigint), 0)
                  INTO reservation_balance
                  FROM inventory_reservation_line WHERE shop_inventory_id = target_inventory_id;
                IF current_reserved::bigint <> reservation_balance THEN
                    RAISE EXCEPTION 'ShopInventory % reserved counter % does not match active reservation lines %.',
                        target_inventory_id, current_reserved, reservation_balance
                        USING ERRCODE = '23514', CONSTRAINT = 'ck_shop_inventory_reservation_balance';
                END IF;
                RETURN NULL;
            END;
            $function$;

            CREATE OR REPLACE FUNCTION assert_inventory_reservation_status()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                target_reservation_id bigint;
                line_count bigint;
                active_quantity bigint;
                consumed_quantity bigint;
                stored_status varchar(24);
                expected_status varchar(24);
            BEGIN
                IF TG_TABLE_NAME = 'inventory_reservation' THEN target_reservation_id := NEW.id;
                ELSE target_reservation_id := NEW.reservation_id; END IF;
                SELECT COUNT(*),
                       COALESCE(SUM(quantity_reserved::bigint - quantity_consumed::bigint - quantity_released::bigint), 0),
                       COALESCE(SUM(quantity_consumed::bigint), 0)
                  INTO line_count, active_quantity, consumed_quantity
                  FROM inventory_reservation_line WHERE reservation_id = target_reservation_id;
                IF line_count = 0 THEN
                    RAISE EXCEPTION 'InventoryReservation must contain at least one line.'
                        USING ERRCODE = '23514', CONSTRAINT = 'ck_inventory_reservation_has_lines';
                END IF;
                expected_status := CASE
                    WHEN active_quantity > 0 AND consumed_quantity > 0 THEN 'PARTIALLY_CONSUMED'
                    WHEN active_quantity > 0 THEN 'ACTIVE'
                    WHEN consumed_quantity > 0 THEN 'CONSUMED'
                    ELSE 'RELEASED'
                END;
                SELECT status INTO stored_status FROM inventory_reservation WHERE id = target_reservation_id;
                IF stored_status IS DISTINCT FROM expected_status THEN
                    RAISE EXCEPTION 'InventoryReservation % status % does not match line state %.',
                        target_reservation_id, stored_status, expected_status
                        USING ERRCODE = '23514', CONSTRAINT = 'ck_inventory_reservation_status_reconciliation';
                END IF;
                RETURN NULL;
            END;
            $function$;

            CREATE OR REPLACE FUNCTION assert_inventory_reservation_consumption()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                target_line_id bigint;
                consumed_quantity integer;
                movement_quantity bigint;
            BEGIN
                IF TG_TABLE_NAME = 'inventory_reservation_line' THEN target_line_id := NEW.id;
                ELSE target_line_id := NEW.inventory_reservation_line_id; END IF;
                IF target_line_id IS NULL THEN RETURN NULL; END IF;
                SELECT quantity_consumed INTO consumed_quantity
                  FROM inventory_reservation_line WHERE id = target_line_id;
                IF NOT FOUND THEN RETURN NULL; END IF;
                SELECT COALESCE(SUM(-quantity_delta::bigint), 0) INTO movement_quantity
                  FROM inventory_movement
                 WHERE inventory_reservation_line_id = target_line_id
                   AND movement_kind = 'SERVICE_CONSUMPTION';
                IF consumed_quantity::bigint <> movement_quantity THEN
                    RAISE EXCEPTION 'Reservation line % consumed quantity % does not match consumption movements %.',
                        target_line_id, consumed_quantity, movement_quantity
                        USING ERRCODE = '23514', CONSTRAINT = 'ck_inventory_reservation_consumption_ledger';
                END IF;
                RETURN NULL;
            END;
            $function$;
            """);

        migrationBuilder.DropIndex(
            name: "ix_inventory_movement_reversal_source",
            table: "inventory_movement");
        migrationBuilder.DropForeignKey(
            name: "FK_inventory_movement_reversal_source",
            table: "inventory_movement");
        migrationBuilder.DropCheckConstraint(
            name: "ck_inventory_movement_reversal_reference",
            table: "inventory_movement");
        migrationBuilder.DropCheckConstraint(
            name: "ck_inventory_movement_kind_delta",
            table: "inventory_movement");
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_movement_kind_delta",
            table: "inventory_movement",
            sql: "(movement_kind IN ('RECEIPT', 'ADJUSTMENT_IN') AND quantity_delta > 0) OR " +
                 "(movement_kind IN ('ADJUSTMENT_OUT', 'SERVICE_CONSUMPTION') AND quantity_delta < 0)");
        migrationBuilder.DropCheckConstraint(
            name: "ck_inventory_movement_reservation_line",
            table: "inventory_movement");
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_movement_reservation_line",
            table: "inventory_movement",
            sql: "(movement_kind = 'SERVICE_CONSUMPTION' AND inventory_reservation_line_id IS NOT NULL) OR " +
                 "(movement_kind <> 'SERVICE_CONSUMPTION' AND inventory_reservation_line_id IS NULL)");
        migrationBuilder.DropColumn(
            name: "reversal_of_inventory_movement_id",
            table: "inventory_movement");
        migrationBuilder.AlterColumn<string>(
            name: "movement_kind",
            table: "inventory_movement",
            type: "character varying(24)",
            maxLength: 24,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(32)",
            oldMaxLength: 32);

        migrationBuilder.DropCheckConstraint(
            name: "ck_inventory_reservation_line_quantities",
            table: "inventory_reservation_line");
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_reservation_line_quantities",
            table: "inventory_reservation_line",
            sql: "quantity_requested > 0 AND quantity_reserved > 0 AND quantity_reserved <= quantity_requested " +
                 "AND quantity_consumed >= 0 AND quantity_released >= 0 " +
                 "AND quantity_consumed::bigint + quantity_released::bigint <= quantity_reserved::bigint");
        migrationBuilder.DropColumn(
            name: "quantity_reversed",
            table: "inventory_reservation_line");
    }
}
