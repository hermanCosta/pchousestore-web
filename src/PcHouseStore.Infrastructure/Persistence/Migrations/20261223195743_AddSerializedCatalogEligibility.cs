using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSerializedCatalogEligibility : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_serialized_unit_product",
                table: "catalog_item",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Existing serialized catalogue products must be backfilled before
            // adding the check constraint that ties this flag to catalogue kind/mode.
            migrationBuilder.Sql("""
                UPDATE catalog_item
                   SET is_serialized_unit_product =
                       (kind = 'PRODUCT' AND inventory_tracking_mode = 'SERIALIZED_UNIT');
                """);

            migrationBuilder.AddUniqueConstraint(
                name: "ak_catalog_item_serialized_unit_eligibility",
                table: "catalog_item",
                columns: new[] { "id", "company_id", "is_serialized_unit_product" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_item_serialized_unit_eligibility",
                table: "catalog_item",
                sql: "is_serialized_unit_product = (kind = 'PRODUCT' AND inventory_tracking_mode = 'SERIALIZED_UNIT')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_item_stock_eligibility_exclusive",
                table: "catalog_item",
                sql: "NOT (is_quantity_tracked_product AND is_serialized_unit_product)");

            // Keep the existing database-owned eligibility maintenance and add
            // the serialized-unit discriminator to the same INSERT trigger.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION maintain_catalog_item_stock_eligibility()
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
                        NEW.is_serialized_unit_product :=
                            (NEW.kind = 'PRODUCT' AND NEW.inventory_tracking_mode = 'SERIALIZED_UNIT');
                    END IF;

                    RETURN NEW;
                END;
                $function$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Restore the quantity-only trigger function before removing the
            // serialized discriminator referenced by the expanded function.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION maintain_catalog_item_stock_eligibility()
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
                """);

            migrationBuilder.DropUniqueConstraint(
                name: "ak_catalog_item_serialized_unit_eligibility",
                table: "catalog_item");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_item_serialized_unit_eligibility",
                table: "catalog_item");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_item_stock_eligibility_exclusive",
                table: "catalog_item");

            migrationBuilder.DropColumn(
                name: "is_serialized_unit_product",
                table: "catalog_item");
        }
    }
}
