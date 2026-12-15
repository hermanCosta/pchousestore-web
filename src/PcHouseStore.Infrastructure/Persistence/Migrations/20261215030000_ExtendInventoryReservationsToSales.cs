using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261215030000_ExtendInventoryReservationsToSales")]
public partial class ExtendInventoryReservationsToSales : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint(
            name: "ak_sale_item_stock_source",
            table: "sale_item",
            columns: new[] { "id", "sale_id", "company_id", "catalog_item_id", "item_kind_snapshot" });

        migrationBuilder.DropForeignKey(
            name: "FK_inventory_reservation_line_header_scope",
            table: "inventory_reservation_line");
        migrationBuilder.DropUniqueConstraint(
            name: "ak_inventory_reservation_scope_order",
            table: "inventory_reservation");

        migrationBuilder.AlterColumn<long>(
            name: "service_order_id",
            table: "inventory_reservation",
            type: "bigint",
            nullable: true,
            oldClrType: typeof(long),
            oldType: "bigint");
        migrationBuilder.AddColumn<long>(
            name: "sale_id",
            table: "inventory_reservation",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddUniqueConstraint(
            name: "ak_inventory_reservation_scope",
            table: "inventory_reservation",
            columns: new[] { "id", "shop_id", "company_id" });
        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_reservation_owner",
            table: "inventory_reservation",
            sql: "(service_order_id IS NOT NULL AND sale_id IS NULL) OR (service_order_id IS NULL AND sale_id IS NOT NULL)");
        migrationBuilder.AddForeignKey(
            name: "FK_inventory_reservation_sale_scope",
            table: "inventory_reservation",
            columns: new[] { "sale_id", "shop_id", "company_id" },
            principalTable: "sale",
            principalColumns: new[] { "id", "shop_id", "company_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AlterColumn<long>(
            name: "service_order_id",
            table: "inventory_reservation_line",
            type: "bigint",
            nullable: true,
            oldClrType: typeof(long),
            oldType: "bigint");
        migrationBuilder.AlterColumn<long>(
            name: "service_order_item_id",
            table: "inventory_reservation_line",
            type: "bigint",
            nullable: true,
            oldClrType: typeof(long),
            oldType: "bigint");
        migrationBuilder.AddColumn<long>(
            name: "sale_id",
            table: "inventory_reservation_line",
            type: "bigint",
            nullable: true);
        migrationBuilder.AddColumn<long>(
            name: "sale_item_id",
            table: "inventory_reservation_line",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_reservation_line_source",
            table: "inventory_reservation_line",
            sql: "(service_order_item_id IS NOT NULL AND sale_item_id IS NULL AND service_order_id IS NOT NULL AND sale_id IS NULL) OR (service_order_item_id IS NULL AND sale_item_id IS NOT NULL AND service_order_id IS NULL AND sale_id IS NOT NULL)");
        migrationBuilder.AddForeignKey(
            name: "FK_inventory_reservation_line_header_scope",
            table: "inventory_reservation_line",
            columns: new[] { "reservation_id", "shop_id", "company_id" },
            principalTable: "inventory_reservation",
            principalColumns: new[] { "id", "shop_id", "company_id" },
            onDelete: ReferentialAction.Restrict);
        migrationBuilder.AddForeignKey(
            name: "FK_inventory_reservation_line_sale_item_product",
            table: "inventory_reservation_line",
            columns: new[] { "sale_item_id", "sale_id", "company_id", "product_catalog_item_id", "source_item_type" },
            principalTable: "sale_item",
            principalColumns: new[] { "id", "sale_id", "company_id", "catalog_item_id", "item_kind_snapshot" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.DropIndex(
            name: "ix_inventory_reservation_line_header_scope",
            table: "inventory_reservation_line");
        migrationBuilder.DropIndex(
            name: "ix_inventory_reservation_line_source_item",
            table: "inventory_reservation_line");
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_sale_time",
            table: "inventory_reservation",
            columns: new[] { "sale_id", "company_id", "shop_id", "created_at", "id" },
            descending: new[] { false, false, false, true, true });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_sale_scope",
            table: "inventory_reservation",
            columns: new[] { "sale_id", "shop_id", "company_id" });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_line_header_scope",
            table: "inventory_reservation_line",
            columns: new[] { "reservation_id", "shop_id", "company_id" });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_line_source_order_item",
            table: "inventory_reservation_line",
            columns: new[] { "service_order_item_id", "service_order_id", "company_id", "product_catalog_item_id", "source_item_type" });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_line_source_sale_item",
            table: "inventory_reservation_line",
            columns: new[] { "sale_item_id", "sale_id", "company_id", "product_catalog_item_id", "source_item_type" });

        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION maintain_inventory_reservation_header()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                current_owner_shop_id bigint;
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'InventoryReservation records cannot be deleted.'
                        USING ERRCODE = '55000';
                ELSIF TG_OP = 'INSERT' THEN
                    IF NEW.service_order_id IS NOT NULL THEN
                        SELECT shop_id INTO current_owner_shop_id
                          FROM service_order
                         WHERE id = NEW.service_order_id AND company_id = NEW.company_id
                         FOR SHARE;
                    ELSE
                        SELECT shop_id INTO current_owner_shop_id
                          FROM sale
                         WHERE id = NEW.sale_id AND company_id = NEW.company_id AND status = 'OPEN'
                         FOR SHARE;
                    END IF;

                    IF NOT FOUND OR current_owner_shop_id <> NEW.shop_id THEN
                        RAISE EXCEPTION 'Reservation Shop must match an active ServiceOrder or Sale in the current Shop.'
                            USING ERRCODE = '23514',
                                  CONSTRAINT = 'ck_inventory_reservation_order_shop';
                    END IF;

                    RETURN NEW;
                END IF;

                IF ROW(NEW.id, NEW.company_id, NEW.shop_id, NEW.service_order_id, NEW.sale_id,
                       NEW.created_by_employee_id, NEW.created_at)
                   IS DISTINCT FROM
                   ROW(OLD.id, OLD.company_id, OLD.shop_id, OLD.service_order_id, OLD.sale_id,
                       OLD.created_by_employee_id, OLD.created_at) THEN
                    RAISE EXCEPTION 'InventoryReservation identity and creation data are immutable.'
                        USING ERRCODE = '55000';
                END IF;

                RETURN NEW;
            END;
            $function$;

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

            CREATE OR REPLACE FUNCTION prevent_reserved_sale_item_mutation()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM inventory_reservation_line
                     WHERE sale_item_id = OLD.id
                ) THEN
                    RAISE EXCEPTION 'SaleItem cannot be changed or removed after its first stock reservation.'
                        USING ERRCODE = '55000';
                END IF;
                IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                RETURN NEW;
            END;
            $function$;

            CREATE TRIGGER trg_sale_item_locked_after_reservation
            BEFORE UPDATE OR DELETE ON sale_item
            FOR EACH ROW EXECUTE FUNCTION prevent_reserved_sale_item_mutation();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $block$
            BEGIN
                IF EXISTS (SELECT 1 FROM inventory_reservation WHERE sale_id IS NOT NULL) OR
                   EXISTS (SELECT 1 FROM inventory_reservation_line WHERE sale_item_id IS NOT NULL) THEN
                    RAISE EXCEPTION 'Cannot roll back Sale reservation extension while Sale reservations exist.';
                END IF;
            END;
            $block$;

            DROP TRIGGER IF EXISTS trg_sale_item_locked_after_reservation ON sale_item;
            DROP FUNCTION IF EXISTS prevent_reserved_sale_item_mutation();

            CREATE OR REPLACE FUNCTION maintain_inventory_reservation_header()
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
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_inventory_reservation_line_sale_item_product",
            table: "inventory_reservation_line");
        migrationBuilder.DropForeignKey(
            name: "FK_inventory_reservation_line_header_scope",
            table: "inventory_reservation_line");
        migrationBuilder.DropForeignKey(
            name: "FK_inventory_reservation_sale_scope",
            table: "inventory_reservation");

        migrationBuilder.DropCheckConstraint("ck_inventory_reservation_line_source", "inventory_reservation_line");
        migrationBuilder.DropCheckConstraint("ck_inventory_reservation_owner", "inventory_reservation");
        migrationBuilder.DropUniqueConstraint("ak_inventory_reservation_scope", "inventory_reservation");
        migrationBuilder.DropUniqueConstraint("ak_sale_item_stock_source", "sale_item");

        migrationBuilder.DropIndex("ix_inventory_reservation_sale_time", "inventory_reservation");
        migrationBuilder.DropIndex("ix_inventory_reservation_sale_scope", "inventory_reservation");
        migrationBuilder.DropIndex("ix_inventory_reservation_line_header_scope", "inventory_reservation_line");
        migrationBuilder.DropIndex("ix_inventory_reservation_line_source_order_item", "inventory_reservation_line");
        migrationBuilder.DropIndex("ix_inventory_reservation_line_source_sale_item", "inventory_reservation_line");

        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_line_header_scope",
            table: "inventory_reservation_line",
            columns: new[] { "reservation_id", "service_order_id", "shop_id", "company_id" });
        migrationBuilder.CreateIndex(
            name: "ix_inventory_reservation_line_source_item",
            table: "inventory_reservation_line",
            columns: new[] { "service_order_item_id", "service_order_id", "company_id", "product_catalog_item_id", "source_item_type" });

        migrationBuilder.AddUniqueConstraint(
            name: "ak_inventory_reservation_scope_order",
            table: "inventory_reservation",
            columns: new[] { "id", "service_order_id", "shop_id", "company_id" });
        migrationBuilder.AddForeignKey(
            name: "FK_inventory_reservation_line_header_scope",
            table: "inventory_reservation_line",
            columns: new[] { "reservation_id", "service_order_id", "shop_id", "company_id" },
            principalTable: "inventory_reservation",
            principalColumns: new[] { "id", "service_order_id", "shop_id", "company_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AlterColumn<long>(
            name: "service_order_item_id",
            table: "inventory_reservation_line",
            type: "bigint",
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint",
            oldNullable: true);
        migrationBuilder.AlterColumn<long>(
            name: "service_order_id",
            table: "inventory_reservation_line",
            type: "bigint",
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint",
            oldNullable: true);
        migrationBuilder.DropColumn(name: "sale_item_id", table: "inventory_reservation_line");
        migrationBuilder.DropColumn(name: "sale_id", table: "inventory_reservation_line");

        migrationBuilder.AlterColumn<long>(
            name: "service_order_id",
            table: "inventory_reservation",
            type: "bigint",
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint",
            oldNullable: true);
        migrationBuilder.DropColumn(name: "sale_id", table: "inventory_reservation");
    }
}
