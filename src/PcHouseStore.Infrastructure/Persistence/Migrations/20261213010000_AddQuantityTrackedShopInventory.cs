using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

public partial class AddQuantityTrackedShopInventory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "is_quantity_tracked_product",
            table: "catalog_item",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.DropCheckConstraint(
            name: "ck_catalog_item_subtype",
            table: "catalog_item");

        migrationBuilder.AddCheckConstraint(
            name: "ck_catalog_item_subtype",
            table: "catalog_item",
            sql: "(kind = 'PRODUCT' AND product_category_id IS NOT NULL AND inventory_tracking_mode IS NOT NULL AND inventory_tracking_mode IN ('QUANTITY', 'SERIALIZED_UNIT') AND service_description IS NULL AND requires_bad_sector_count = FALSE) OR (kind = 'SERVICE' AND product_category_id IS NULL AND inventory_tracking_mode IS NULL AND service_description IS NOT NULL)");

        migrationBuilder.Sql("""
            UPDATE catalog_item
               SET is_quantity_tracked_product = (kind = 'PRODUCT' AND inventory_tracking_mode = 'QUANTITY');
            """);

        migrationBuilder.AddCheckConstraint(
            name: "ck_catalog_item_quantity_stock_eligibility",
            table: "catalog_item",
            sql: "is_quantity_tracked_product = (kind = 'PRODUCT' AND inventory_tracking_mode = 'QUANTITY')");

        migrationBuilder.AddUniqueConstraint(
            name: "ak_catalog_item_quantity_stock_eligibility",
            table: "catalog_item",
            columns: new[] { "id", "company_id", "is_quantity_tracked_product" });

        migrationBuilder.Sql("""
            CREATE FUNCTION maintain_catalog_item_stock_eligibility()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            BEGIN
                IF TG_OP = 'UPDATE' AND
                   (NEW.kind IS DISTINCT FROM OLD.kind OR
                    NEW.inventory_tracking_mode IS DISTINCT FROM OLD.inventory_tracking_mode) THEN
                    RAISE EXCEPTION
                        'Catalog item kind and inventory tracking mode are immutable after creation.'
                        USING ERRCODE = '55000';
                END IF;

                IF TG_OP = 'INSERT' THEN
                    NEW.is_quantity_tracked_product :=
                        (NEW.kind = 'PRODUCT' AND NEW.inventory_tracking_mode = 'QUANTITY');
                END IF;

                RETURN NEW;
            END;
            $function$;

            CREATE TRIGGER trg_catalog_item_stock_eligibility_immutable
            BEFORE INSERT OR UPDATE OF kind, inventory_tracking_mode ON catalog_item
            FOR EACH ROW EXECUTE FUNCTION maintain_catalog_item_stock_eligibility();
            """);

        migrationBuilder.CreateTable(
            name: "shop_inventory",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                product_catalog_item_id = table.Column<long>(type: "bigint", nullable: false),
                is_quantity_tracked_product = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                quantity_on_hand = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                quantity_reserved = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_shop_inventory", x => x.id);
                table.UniqueConstraint("ak_shop_inventory_scope_product",
                    x => new { x.id, x.shop_id, x.company_id, x.product_catalog_item_id });
                table.CheckConstraint("ck_shop_inventory_quantity_product", "is_quantity_tracked_product = TRUE");
                table.CheckConstraint("ck_shop_inventory_quantity_reserved", "quantity_reserved >= 0");
                table.ForeignKey("FK_shop_inventory_shop_shop_id_company_id",
                    x => new { x.shop_id, x.company_id }, "shop", new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_shop_inventory_catalog_item_eligibility",
                    x => new { x.product_catalog_item_id, x.company_id, x.is_quantity_tracked_product },
                    "catalog_item", new[] { "id", "company_id", "is_quantity_tracked_product" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "inventory_movement",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                product_catalog_item_id = table.Column<long>(type: "bigint", nullable: false),
                shop_inventory_id = table.Column<long>(type: "bigint", nullable: false),
                quantity_delta = table.Column<int>(type: "integer", nullable: false),
                movement_kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                employee_id = table.Column<long>(type: "bigint", nullable: false),
                occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inventory_movement", x => x.id);
                table.CheckConstraint("ck_inventory_movement_quantity_delta", "quantity_delta <> 0");
                table.CheckConstraint("ck_inventory_movement_kind_delta",
                    "(movement_kind IN ('RECEIPT', 'ADJUSTMENT_IN') AND quantity_delta > 0) OR (movement_kind = 'ADJUSTMENT_OUT' AND quantity_delta < 0)");
                table.CheckConstraint("ck_inventory_movement_reason", "length(btrim(reason)) > 0");
                table.ForeignKey("FK_inventory_movement_shop_inventory_scope",
                    x => new { x.shop_inventory_id, x.shop_id, x.company_id, x.product_catalog_item_id },
                    "shop_inventory", new[] { "id", "shop_id", "company_id", "product_catalog_item_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_inventory_movement_shop_shop_id_company_id",
                    x => new { x.shop_id, x.company_id }, "shop", new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_inventory_movement_employee_employee_id_company_id",
                    x => new { x.employee_id, x.company_id }, "employee", new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex("uq_shop_inventory_shop_product", "shop_inventory",
            new[] { "shop_id", "product_catalog_item_id" }, unique: true);
        migrationBuilder.CreateIndex("ix_shop_inventory_shop_company", "shop_inventory",
            new[] { "shop_id", "company_id" });
        migrationBuilder.CreateIndex("ix_shop_inventory_catalog_item_eligibility", "shop_inventory",
            new[] { "product_catalog_item_id", "company_id", "is_quantity_tracked_product" });
        migrationBuilder.CreateIndex("ix_inventory_movement_inventory_scope", "inventory_movement",
            new[] { "shop_inventory_id", "shop_id", "company_id", "product_catalog_item_id" });
        migrationBuilder.CreateIndex("ix_inventory_movement_shop_product_time", "inventory_movement",
            new[] { "shop_id", "product_catalog_item_id", "occurred_at", "id" },
            descending: new[] { false, false, true, true });
        migrationBuilder.CreateIndex("ix_inventory_movement_shop_company", "inventory_movement",
            new[] { "shop_id", "company_id" });
        migrationBuilder.CreateIndex("ix_inventory_movement_employee_company", "inventory_movement",
            new[] { "employee_id", "company_id" });

        migrationBuilder.Sql("""
            CREATE FUNCTION assert_shop_inventory_ledger_balance()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $function$
            DECLARE
                target_inventory_id bigint;
                current_balance integer;
                ledger_balance bigint;
            BEGIN
                IF TG_TABLE_NAME = 'shop_inventory' THEN
                    target_inventory_id := NEW.id;
                ELSE
                    target_inventory_id := NEW.shop_inventory_id;
                END IF;

                SELECT quantity_on_hand
                  INTO current_balance
                  FROM shop_inventory
                 WHERE id = target_inventory_id;

                IF NOT FOUND THEN
                    RETURN NULL;
                END IF;

                SELECT COALESCE(SUM(quantity_delta::bigint), 0)
                  INTO ledger_balance
                  FROM inventory_movement
                 WHERE shop_inventory_id = target_inventory_id;

                IF current_balance::bigint <> ledger_balance THEN
                    RAISE EXCEPTION
                        'ShopInventory % balance % does not match movement ledger %.',
                        target_inventory_id, current_balance, ledger_balance
                        USING ERRCODE = '23514',
                              CONSTRAINT = 'ck_shop_inventory_ledger_balance';
                END IF;

                RETURN NULL;
            END;
            $function$;

            CREATE CONSTRAINT TRIGGER trg_shop_inventory_ledger_balance
            AFTER INSERT OR UPDATE ON shop_inventory
            DEFERRABLE INITIALLY DEFERRED
            FOR EACH ROW EXECUTE FUNCTION assert_shop_inventory_ledger_balance();

            CREATE CONSTRAINT TRIGGER trg_inventory_movement_ledger_balance
            AFTER INSERT ON inventory_movement
            DEFERRABLE INITIALLY DEFERRED
            FOR EACH ROW EXECUTE FUNCTION assert_shop_inventory_ledger_balance();

            CREATE TRIGGER trg_inventory_movement_no_update_delete
            BEFORE UPDATE OR DELETE ON inventory_movement
            FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_mutation();

            CREATE TRIGGER trg_inventory_movement_no_truncate
            BEFORE TRUNCATE ON inventory_movement
            FOR EACH STATEMENT EXECUTE FUNCTION prevent_append_only_mutation();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS trg_inventory_movement_no_truncate ON inventory_movement;
            DROP TRIGGER IF EXISTS trg_inventory_movement_no_update_delete ON inventory_movement;
            DROP TRIGGER IF EXISTS trg_inventory_movement_ledger_balance ON inventory_movement;
            DROP TRIGGER IF EXISTS trg_shop_inventory_ledger_balance ON shop_inventory;
            DROP FUNCTION IF EXISTS assert_shop_inventory_ledger_balance();
            DROP TRIGGER IF EXISTS trg_catalog_item_stock_eligibility_immutable ON catalog_item;
            DROP FUNCTION IF EXISTS maintain_catalog_item_stock_eligibility();
            """);

        migrationBuilder.DropTable(name: "inventory_movement");
        migrationBuilder.DropTable(name: "shop_inventory");
        migrationBuilder.DropUniqueConstraint(
            name: "ak_catalog_item_quantity_stock_eligibility",
            table: "catalog_item");
        migrationBuilder.DropCheckConstraint(
            name: "ck_catalog_item_quantity_stock_eligibility",
            table: "catalog_item");
        migrationBuilder.DropColumn(name: "is_quantity_tracked_product", table: "catalog_item");
        migrationBuilder.DropCheckConstraint(name: "ck_catalog_item_subtype", table: "catalog_item");
        migrationBuilder.AddCheckConstraint(
            name: "ck_catalog_item_subtype",
            table: "catalog_item",
            sql: "(kind = 'PRODUCT' AND product_category_id IS NOT NULL AND inventory_tracking_mode IN ('QUANTITY', 'SERIALIZED_UNIT') AND service_description IS NULL AND requires_bad_sector_count = FALSE) OR (kind = 'SERVICE' AND product_category_id IS NULL AND inventory_tracking_mode IS NULL AND service_description IS NOT NULL)");
    }
}
