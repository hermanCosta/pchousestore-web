using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

public partial class AddServiceOrderInventoryReservations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint(
            name: "ak_service_order_item_stock_source",
            table: "service_order_item",
            columns: new[] { "id", "service_order_id", "company_id", "catalog_item_id", "item_type" });

        migrationBuilder.CreateTable(
            name: "inventory_reservation",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                service_order_id = table.Column<long>(type: "bigint", nullable: false),
                created_by_employee_id = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "ACTIVE")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inventory_reservation", x => x.id);
                table.UniqueConstraint("ak_inventory_reservation_scope_order",
                    x => new { x.id, x.service_order_id, x.shop_id, x.company_id });
                table.CheckConstraint("ck_inventory_reservation_status",
                    "status IN ('ACTIVE', 'PARTIALLY_CONSUMED', 'CONSUMED', 'RELEASED')");
                table.ForeignKey("FK_inventory_reservation_service_order_scope",
                    x => new { x.service_order_id, x.company_id },
                    "service_order", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_inventory_reservation_shop_scope",
                    x => new { x.shop_id, x.company_id }, "shop", new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_inventory_reservation_employee_company",
                    x => new { x.created_by_employee_id, x.company_id }, "employee", new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "inventory_reservation_line",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                service_order_id = table.Column<long>(type: "bigint", nullable: false),
                reservation_id = table.Column<long>(type: "bigint", nullable: false),
                service_order_item_id = table.Column<long>(type: "bigint", nullable: false),
                product_catalog_item_id = table.Column<long>(type: "bigint", nullable: false),
                shop_inventory_id = table.Column<long>(type: "bigint", nullable: false),
                source_item_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "PRODUCT"),
                quantity_requested = table.Column<int>(type: "integer", nullable: false),
                quantity_reserved = table.Column<int>(type: "integer", nullable: false),
                quantity_consumed = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                quantity_released = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inventory_reservation_line", x => x.id);
                table.UniqueConstraint("ak_inventory_reservation_line_inventory_scope",
                    x => new { x.id, x.shop_inventory_id, x.shop_id, x.company_id, x.product_catalog_item_id });
                table.CheckConstraint("ck_inventory_reservation_line_product_source", "source_item_type = 'PRODUCT'");
                table.CheckConstraint("ck_inventory_reservation_line_quantities",
                    "quantity_requested > 0 AND quantity_reserved > 0 AND quantity_reserved <= quantity_requested " +
                    "AND quantity_consumed >= 0 AND quantity_released >= 0 " +
                    "AND quantity_consumed::bigint + quantity_released::bigint <= quantity_reserved::bigint");
                table.ForeignKey("FK_inventory_reservation_line_header_scope",
                    x => new { x.reservation_id, x.service_order_id, x.shop_id, x.company_id },
                    "inventory_reservation", new[] { "id", "service_order_id", "shop_id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_inventory_reservation_line_service_order_item_product",
                    x => new { x.service_order_item_id, x.service_order_id, x.company_id, x.product_catalog_item_id, x.source_item_type },
                    "service_order_item", new[] { "id", "service_order_id", "company_id", "catalog_item_id", "item_type" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_inventory_reservation_line_shop_inventory_scope",
                    x => new { x.shop_inventory_id, x.shop_id, x.company_id, x.product_catalog_item_id },
                    "shop_inventory", new[] { "id", "shop_id", "company_id", "product_catalog_item_id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddColumn<long>(
            name: "inventory_reservation_line_id",
            table: "inventory_movement",
            type: "bigint",
            nullable: true);

        migrationBuilder.DropCheckConstraint(
            name: "ck_inventory_movement_kind_delta",
            table: "inventory_movement");
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_movement_kind_delta",
            table: "inventory_movement",
            sql: "(movement_kind IN ('RECEIPT', 'ADJUSTMENT_IN') AND quantity_delta > 0) OR " +
                 "(movement_kind IN ('ADJUSTMENT_OUT', 'SERVICE_CONSUMPTION') AND quantity_delta < 0)");
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_movement_reservation_line",
            table: "inventory_movement",
            sql: "(movement_kind = 'SERVICE_CONSUMPTION' AND inventory_reservation_line_id IS NOT NULL) OR " +
                 "(movement_kind <> 'SERVICE_CONSUMPTION' AND inventory_reservation_line_id IS NULL)");

        migrationBuilder.AddForeignKey(
            name: "FK_inventory_movement_reservation_line_scope",
            table: "inventory_movement",
            columns: new[] { "inventory_reservation_line_id", "shop_inventory_id", "shop_id", "company_id", "product_catalog_item_id" },
            principalTable: "inventory_reservation_line",
            principalColumns: new[] { "id", "shop_inventory_id", "shop_id", "company_id", "product_catalog_item_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_order_time",
            table: "inventory_reservation",
            columns: new[] { "service_order_id", "company_id", "shop_id", "created_at", "id" },
            descending: new[] { false, false, false, true, true });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_shop_status",
            table: "inventory_reservation",
            columns: new[] { "shop_id", "company_id", "status", "created_at" },
            descending: new[] { false, false, false, true });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_employee_company",
            table: "inventory_reservation",
            columns: new[] { "created_by_employee_id", "company_id" });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_line_header_scope",
            table: "inventory_reservation_line",
            columns: new[] { "reservation_id", "service_order_id", "shop_id", "company_id" });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_line_source_item",
            table: "inventory_reservation_line",
            columns: new[] { "service_order_item_id", "service_order_id", "company_id", "product_catalog_item_id", "source_item_type" });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_line_inventory_scope",
            table: "inventory_reservation_line",
            columns: new[] { "shop_inventory_id", "shop_id", "company_id", "product_catalog_item_id" });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_movement_reservation_line_scope",
            table: "inventory_movement",
            columns: new[] { "inventory_reservation_line_id", "shop_inventory_id", "shop_id", "company_id", "product_catalog_item_id" },
            filter: "inventory_reservation_line_id IS NOT NULL");

        migrationBuilder.Sql("""
            CREATE FUNCTION maintain_inventory_reservation_header()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                current_order_shop_id bigint;
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'InventoryReservation records cannot be deleted.'
                        USING ERRCODE = '55000';
                ELSIF TG_OP = 'INSERT' THEN
                    SELECT shop_id
                      INTO current_order_shop_id
                      FROM service_order
                     WHERE id = NEW.service_order_id
                       AND company_id = NEW.company_id
                     FOR SHARE;

                    IF NOT FOUND OR current_order_shop_id <> NEW.shop_id THEN
                        RAISE EXCEPTION 'Reservation Shop must match the ServiceOrder current Shop when the reservation is created.'
                            USING ERRCODE = '23514',
                                  CONSTRAINT = 'ck_inventory_reservation_order_shop';
                    END IF;

                    RETURN NEW;
                END IF;

                IF ROW(NEW.id, NEW.company_id, NEW.shop_id, NEW.service_order_id,
                       NEW.created_by_employee_id, NEW.created_at)
                   IS DISTINCT FROM
                   ROW(OLD.id, OLD.company_id, OLD.shop_id, OLD.service_order_id,
                       OLD.created_by_employee_id, OLD.created_at) THEN
                    RAISE EXCEPTION 'InventoryReservation identity and creation data are immutable.'
                        USING ERRCODE = '55000';
                END IF;

                RETURN NEW;
            END;
            $function$;

            CREATE TRIGGER trg_inventory_reservation_immutable
            BEFORE INSERT OR UPDATE OR DELETE ON inventory_reservation
            FOR EACH ROW EXECUTE FUNCTION maintain_inventory_reservation_header();

            CREATE FUNCTION prevent_reserved_service_order_item_mutation()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            BEGIN
                IF EXISTS (
                    SELECT 1
                      FROM inventory_reservation_line
                     WHERE service_order_item_id = OLD.id
                ) THEN
                    RAISE EXCEPTION 'ServiceOrderItem cannot be changed or removed after its first stock reservation.'
                        USING ERRCODE = '55000';
                END IF;

                IF TG_OP = 'DELETE' THEN
                    RETURN OLD;
                END IF;

                RETURN NEW;
            END;
            $function$;

            CREATE TRIGGER trg_service_order_item_locked_after_reservation
            BEFORE UPDATE OR DELETE ON service_order_item
            FOR EACH ROW EXECUTE FUNCTION prevent_reserved_service_order_item_mutation();

            CREATE FUNCTION maintain_inventory_reservation_line()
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

            CREATE TRIGGER trg_inventory_reservation_line_maintain_counter
            BEFORE INSERT OR UPDATE OR DELETE ON inventory_reservation_line
            FOR EACH ROW EXECUTE FUNCTION maintain_inventory_reservation_line();

            CREATE FUNCTION refresh_inventory_reservation_status()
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

                UPDATE inventory_reservation
                   SET status = next_status
                 WHERE id = target_reservation_id;

                RETURN NULL;
            END;
            $function$;

            CREATE TRIGGER trg_inventory_reservation_line_refresh_status
            AFTER INSERT OR UPDATE ON inventory_reservation_line
            FOR EACH ROW EXECUTE FUNCTION refresh_inventory_reservation_status();

            CREATE FUNCTION assert_shop_inventory_reservation_balance()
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

                SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_consumed::bigint - quantity_released::bigint), 0)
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

            CREATE CONSTRAINT TRIGGER trg_shop_inventory_reservation_balance
            AFTER INSERT OR UPDATE ON shop_inventory
            DEFERRABLE INITIALLY DEFERRED
            FOR EACH ROW EXECUTE FUNCTION assert_shop_inventory_reservation_balance();

            CREATE CONSTRAINT TRIGGER trg_inventory_reservation_line_reserved_balance
            AFTER INSERT OR UPDATE ON inventory_reservation_line
            DEFERRABLE INITIALLY DEFERRED
            FOR EACH ROW EXECUTE FUNCTION assert_shop_inventory_reservation_balance();

            CREATE FUNCTION assert_inventory_reservation_status()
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
                       COALESCE(SUM(quantity_reserved::bigint - quantity_consumed::bigint - quantity_released::bigint), 0),
                       COALESCE(SUM(quantity_consumed::bigint), 0)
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

            CREATE CONSTRAINT TRIGGER trg_inventory_reservation_status
            AFTER INSERT OR UPDATE ON inventory_reservation
            DEFERRABLE INITIALLY DEFERRED
            FOR EACH ROW EXECUTE FUNCTION assert_inventory_reservation_status();

            CREATE CONSTRAINT TRIGGER trg_inventory_reservation_line_status
            AFTER INSERT OR UPDATE ON inventory_reservation_line
            DEFERRABLE INITIALLY DEFERRED
            FOR EACH ROW EXECUTE FUNCTION assert_inventory_reservation_status();

            CREATE FUNCTION assert_inventory_reservation_consumption()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                target_line_id bigint;
                consumed_quantity integer;
                movement_quantity bigint;
            BEGIN
                IF TG_TABLE_NAME = 'inventory_reservation_line' THEN
                    target_line_id := NEW.id;
                ELSE
                    target_line_id := NEW.inventory_reservation_line_id;
                END IF;

                IF target_line_id IS NULL THEN
                    RETURN NULL;
                END IF;

                SELECT quantity_consumed
                  INTO consumed_quantity
                  FROM inventory_reservation_line
                 WHERE id = target_line_id;

                IF NOT FOUND THEN
                    RETURN NULL;
                END IF;

                SELECT COALESCE(SUM(-quantity_delta::bigint), 0)
                  INTO movement_quantity
                  FROM inventory_movement
                 WHERE inventory_reservation_line_id = target_line_id
                   AND movement_kind = 'SERVICE_CONSUMPTION';

                IF consumed_quantity::bigint <> movement_quantity THEN
                    RAISE EXCEPTION
                        'Reservation line % consumed quantity % does not match consumption movements %.',
                        target_line_id, consumed_quantity, movement_quantity
                        USING ERRCODE = '23514',
                              CONSTRAINT = 'ck_inventory_reservation_consumption_ledger';
                END IF;

                RETURN NULL;
            END;
            $function$;

            CREATE CONSTRAINT TRIGGER trg_inventory_reservation_line_consumption
            AFTER INSERT OR UPDATE ON inventory_reservation_line
            DEFERRABLE INITIALLY DEFERRED
            FOR EACH ROW EXECUTE FUNCTION assert_inventory_reservation_consumption();

            CREATE CONSTRAINT TRIGGER trg_inventory_movement_reservation_consumption
            AFTER INSERT ON inventory_movement
            DEFERRABLE INITIALLY DEFERRED
            FOR EACH ROW EXECUTE FUNCTION assert_inventory_reservation_consumption();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS trg_inventory_movement_reservation_consumption ON inventory_movement;
            DROP TRIGGER IF EXISTS trg_inventory_reservation_line_consumption ON inventory_reservation_line;
            DROP FUNCTION IF EXISTS assert_inventory_reservation_consumption();
            DROP TRIGGER IF EXISTS trg_inventory_reservation_line_status ON inventory_reservation_line;
            DROP TRIGGER IF EXISTS trg_inventory_reservation_status ON inventory_reservation;
            DROP FUNCTION IF EXISTS assert_inventory_reservation_status();
            DROP TRIGGER IF EXISTS trg_inventory_reservation_line_reserved_balance ON inventory_reservation_line;
            DROP TRIGGER IF EXISTS trg_shop_inventory_reservation_balance ON shop_inventory;
            DROP FUNCTION IF EXISTS assert_shop_inventory_reservation_balance();
            DROP TRIGGER IF EXISTS trg_inventory_reservation_line_refresh_status ON inventory_reservation_line;
            DROP FUNCTION IF EXISTS refresh_inventory_reservation_status();
            DROP TRIGGER IF EXISTS trg_inventory_reservation_line_maintain_counter ON inventory_reservation_line;
            DROP FUNCTION IF EXISTS maintain_inventory_reservation_line();
            DROP TRIGGER IF EXISTS trg_service_order_item_locked_after_reservation ON service_order_item;
            DROP FUNCTION IF EXISTS prevent_reserved_service_order_item_mutation();
            DROP TRIGGER IF EXISTS trg_inventory_reservation_immutable ON inventory_reservation;
            DROP FUNCTION IF EXISTS maintain_inventory_reservation_header();
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_inventory_movement_reservation_line_scope",
            table: "inventory_movement");
        migrationBuilder.DropCheckConstraint(
            name: "ck_inventory_movement_reservation_line",
            table: "inventory_movement");
        migrationBuilder.DropCheckConstraint(
            name: "ck_inventory_movement_kind_delta",
            table: "inventory_movement");
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_movement_kind_delta",
            table: "inventory_movement",
            sql: "(movement_kind IN ('RECEIPT', 'ADJUSTMENT_IN') AND quantity_delta > 0) OR " +
                 "(movement_kind = 'ADJUSTMENT_OUT' AND quantity_delta < 0)");

        migrationBuilder.DropColumn(
            name: "inventory_reservation_line_id",
            table: "inventory_movement");

        migrationBuilder.DropTable(name: "inventory_reservation_line");
        migrationBuilder.DropTable(name: "inventory_reservation");

        migrationBuilder.DropUniqueConstraint(
            name: "ak_service_order_item_stock_source",
            table: "service_order_item");
    }
}
