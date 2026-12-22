using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261222180000_AddCorrectiveStockTransferReconciliation")]
public sealed class AddCorrectiveStockTransferReconciliation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE stock_transfer
                ADD COLUMN corrects_discrepancy_id bigint NULL;

            ALTER TABLE stock_transfer_discrepancy
                ADD CONSTRAINT ak_stock_transfer_discrepancy_id_company UNIQUE (id, company_id);

            ALTER TABLE stock_transfer
                ADD CONSTRAINT fk_stock_transfer_corrects_discrepancy_scope
                FOREIGN KEY (corrects_discrepancy_id, company_id)
                REFERENCES stock_transfer_discrepancy (id, company_id) ON DELETE RESTRICT;

            CREATE UNIQUE INDEX uq_stock_transfer_corrects_discrepancy
                ON stock_transfer (corrects_discrepancy_id)
                WHERE corrects_discrepancy_id IS NOT NULL;

            CREATE OR REPLACE FUNCTION guard_corrective_stock_transfer_header()
            RETURNS trigger LANGUAGE plpgsql AS $corrective$
            DECLARE
                original_source_shop_id bigint;
                original_destination_shop_id bigint;
                discrepancy_status text;
                discrepancy_type text;
            BEGIN
                IF TG_OP = 'UPDATE' THEN
                    IF NEW.corrects_discrepancy_id IS DISTINCT FROM OLD.corrects_discrepancy_id THEN
                        RAISE EXCEPTION 'corrective_transfer_discrepancy_link_is_immutable'
                            USING ERRCODE = '55000';
                    END IF;
                    RETURN NEW;
                END IF;
                IF NEW.corrects_discrepancy_id IS NULL THEN
                    RETURN NEW;
                END IF;

                SELECT t.source_shop_id, t.destination_shop_id, d.status, d.discrepancy_type
                INTO original_source_shop_id, original_destination_shop_id, discrepancy_status, discrepancy_type
                FROM stock_transfer_discrepancy d
                JOIN stock_transfer t ON t.id = d.transfer_id AND t.company_id = d.company_id
                WHERE d.id = NEW.corrects_discrepancy_id AND d.company_id = NEW.company_id
                FOR UPDATE OF d, t;

                IF NOT FOUND OR discrepancy_status <> 'OPEN'
                   OR discrepancy_type NOT IN ('SHORT', 'DAMAGED')
                   OR NEW.source_shop_id <> original_source_shop_id
                   OR NEW.destination_shop_id <> original_destination_shop_id THEN
                    RAISE EXCEPTION 'corrective_transfer_discrepancy_scope_invalid'
                        USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $corrective$;

            CREATE TRIGGER trg_corrective_stock_transfer_header_guard
                BEFORE INSERT OR UPDATE ON stock_transfer
                FOR EACH ROW EXECUTE FUNCTION guard_corrective_stock_transfer_header();

            CREATE OR REPLACE FUNCTION guard_corrective_stock_transfer_line()
            RETURNS trigger LANGUAGE plpgsql AS $corrective$
            DECLARE
                discrepancy stock_transfer_discrepancy%ROWTYPE;
                correction_quantity integer;
                original_product_id bigint;
            BEGIN
                IF TG_OP <> 'INSERT' THEN
                    RETURN NEW;
                END IF;
                SELECT d.* INTO discrepancy
                FROM stock_transfer t
                JOIN stock_transfer_discrepancy d
                  ON d.id = t.corrects_discrepancy_id AND d.company_id = t.company_id
                WHERE t.id = NEW.transfer_id AND t.company_id = NEW.company_id
                FOR UPDATE OF d;
                IF NOT FOUND THEN
                    RETURN NEW;
                END IF;

                SELECT product_catalog_item_id INTO original_product_id
                FROM stock_transfer_line
                WHERE id = discrepancy.stock_transfer_line_id
                  AND transfer_id = discrepancy.transfer_id
                  AND company_id = discrepancy.company_id;
                correction_quantity := CASE
                    WHEN discrepancy.discrepancy_type = 'SHORT'
                        THEN discrepancy.expected_quantity - discrepancy.observed_quantity
                    WHEN discrepancy.discrepancy_type = 'DAMAGED'
                        THEN discrepancy.observed_quantity
                    ELSE 0
                END;
                IF discrepancy.status <> 'OPEN'
                   OR discrepancy.stock_transfer_line_id IS NULL
                   OR NEW.product_catalog_item_id <> original_product_id
                   OR NEW.quantity_requested <> correction_quantity
                   OR EXISTS (SELECT 1 FROM stock_transfer_line WHERE transfer_id = NEW.transfer_id) THEN
                    RAISE EXCEPTION 'corrective_transfer_line_mismatch'
                        USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $corrective$;

            CREATE TRIGGER trg_corrective_stock_transfer_line_guard
                BEFORE INSERT ON stock_transfer_line
                FOR EACH ROW EXECUTE FUNCTION guard_corrective_stock_transfer_line();

            CREATE OR REPLACE FUNCTION guard_corrective_discrepancy_resolution()
            RETURNS trigger LANGUAGE plpgsql AS $corrective$
            DECLARE
                linked_discrepancy_id bigint;
            BEGIN
                IF NEW.status = 'RESOLVED_BY_CORRECTIVE_TRANSFER' THEN
                    SELECT corrects_discrepancy_id INTO linked_discrepancy_id
                    FROM stock_transfer
                    WHERE id = NEW.resolution_transfer_id
                      AND company_id = NEW.company_id;
                    IF linked_discrepancy_id IS DISTINCT FROM NEW.id THEN
                        RAISE EXCEPTION 'corrective_resolution_transfer_link_mismatch'
                            USING ERRCODE = '23514';
                    END IF;
                END IF;
                RETURN NEW;
            END;
            $corrective$;

            CREATE TRIGGER trg_corrective_discrepancy_resolution_guard
                BEFORE UPDATE ON stock_transfer_discrepancy
                FOR EACH ROW EXECUTE FUNCTION guard_corrective_discrepancy_resolution();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $block$
            BEGIN
                IF EXISTS (SELECT 1 FROM stock_transfer WHERE corrects_discrepancy_id IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM stock_transfer_discrepancy
                              WHERE status = 'RESOLVED_BY_CORRECTIVE_TRANSFER') THEN
                    RAISE EXCEPTION
                        'Cannot remove corrective transfer reconciliation while corrective transfer records exist.';
                END IF;
            END;
            $block$;
            DROP TRIGGER IF EXISTS trg_corrective_discrepancy_resolution_guard ON stock_transfer_discrepancy;
            DROP FUNCTION IF EXISTS guard_corrective_discrepancy_resolution();
            DROP TRIGGER IF EXISTS trg_corrective_stock_transfer_line_guard ON stock_transfer_line;
            DROP FUNCTION IF EXISTS guard_corrective_stock_transfer_line();
            DROP TRIGGER IF EXISTS trg_corrective_stock_transfer_header_guard ON stock_transfer;
            DROP FUNCTION IF EXISTS guard_corrective_stock_transfer_header();
            DROP INDEX IF EXISTS uq_stock_transfer_corrects_discrepancy;
            ALTER TABLE stock_transfer
                DROP CONSTRAINT IF EXISTS fk_stock_transfer_corrects_discrepancy_scope,
                DROP COLUMN IF EXISTS corrects_discrepancy_id;
            ALTER TABLE stock_transfer_discrepancy
                DROP CONSTRAINT IF EXISTS ak_stock_transfer_discrepancy_id_company;
            """);
    }
}
