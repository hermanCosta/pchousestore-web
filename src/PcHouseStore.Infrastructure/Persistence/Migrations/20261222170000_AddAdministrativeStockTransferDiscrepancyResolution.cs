using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261222170000_AddAdministrativeStockTransferDiscrepancyResolution")]
public sealed class AddAdministrativeStockTransferDiscrepancyResolution : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE stock_transfer_discrepancy
                DROP CONSTRAINT ck_stock_transfer_discrepancy_status;

            ALTER TABLE stock_transfer_discrepancy
                ADD CONSTRAINT ck_stock_transfer_discrepancy_status CHECK (
                    status IN ('OPEN', 'RESOLVED_BY_RECEIPT',
                               'RESOLVED_BY_CORRECTIVE_TRANSFER', 'RESOLVED_ADMINISTRATIVELY'));

            ALTER TABLE stock_transfer_discrepancy
                DROP CONSTRAINT ck_stock_transfer_discrepancy_resolution;

            ALTER TABLE stock_transfer_discrepancy
                ADD CONSTRAINT ck_stock_transfer_discrepancy_resolution CHECK (
                    (status = 'OPEN'
                        AND resolved_at IS NULL
                        AND resolved_by_employee_id IS NULL
                        AND resolution_reason IS NULL
                        AND resolution_transfer_id IS NULL)
                    OR
                    (status = 'RESOLVED_BY_RECEIPT'
                        AND resolved_at IS NOT NULL
                        AND resolved_by_employee_id IS NOT NULL
                        AND resolution_reason IS NOT NULL
                        AND length(btrim(resolution_reason)) > 0
                        AND resolution_transfer_id IS NULL)
                    OR
                    (status = 'RESOLVED_BY_CORRECTIVE_TRANSFER'
                        AND resolved_at IS NOT NULL
                        AND resolved_by_employee_id IS NOT NULL
                        AND resolution_reason IS NOT NULL
                        AND length(btrim(resolution_reason)) > 0
                        AND resolution_transfer_id IS NOT NULL
                        AND resolution_transfer_id <> transfer_id)
                    OR
                    (status = 'RESOLVED_ADMINISTRATIVELY'
                        AND resolved_at IS NOT NULL
                        AND resolved_by_employee_id IS NOT NULL
                        AND resolution_reason IS NOT NULL
                        AND length(btrim(resolution_reason)) > 0
                        AND resolution_transfer_id IS NULL));
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $block$
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM stock_transfer_discrepancy
                    WHERE status = 'RESOLVED_ADMINISTRATIVELY'
                ) THEN
                    RAISE EXCEPTION
                        'Cannot remove administrative discrepancy resolution while audit records exist.';
                END IF;
            END;
            $block$;

            ALTER TABLE stock_transfer_discrepancy
                DROP CONSTRAINT ck_stock_transfer_discrepancy_resolution;

            ALTER TABLE stock_transfer_discrepancy
                DROP CONSTRAINT ck_stock_transfer_discrepancy_status;

            ALTER TABLE stock_transfer_discrepancy
                ADD CONSTRAINT ck_stock_transfer_discrepancy_status CHECK (
                    status IN ('OPEN', 'RESOLVED_BY_RECEIPT', 'RESOLVED_BY_CORRECTIVE_TRANSFER'));

            ALTER TABLE stock_transfer_discrepancy
                ADD CONSTRAINT ck_stock_transfer_discrepancy_resolution CHECK (
                    (status = 'OPEN'
                        AND resolved_at IS NULL
                        AND resolved_by_employee_id IS NULL
                        AND resolution_reason IS NULL
                        AND resolution_transfer_id IS NULL)
                    OR
                    (status = 'RESOLVED_BY_RECEIPT'
                        AND resolved_at IS NOT NULL
                        AND resolved_by_employee_id IS NOT NULL
                        AND resolution_reason IS NOT NULL
                        AND length(btrim(resolution_reason)) > 0
                        AND resolution_transfer_id IS NULL)
                    OR
                    (status = 'RESOLVED_BY_CORRECTIVE_TRANSFER'
                        AND resolved_at IS NOT NULL
                        AND resolved_by_employee_id IS NOT NULL
                        AND resolution_reason IS NOT NULL
                        AND length(btrim(resolution_reason)) > 0
                        AND resolution_transfer_id IS NOT NULL
                        AND resolution_transfer_id <> transfer_id));
            """);
    }
}
