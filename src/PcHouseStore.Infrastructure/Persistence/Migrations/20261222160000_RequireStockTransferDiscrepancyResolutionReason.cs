using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261222160000_RequireStockTransferDiscrepancyResolutionReason")]
public sealed class RequireStockTransferDiscrepancyResolutionReason : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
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
                        AND resolution_transfer_id <> transfer_id));
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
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
                        AND length(btrim(resolution_reason)) > 0
                        AND resolution_transfer_id IS NULL)
                    OR
                    (status = 'RESOLVED_BY_CORRECTIVE_TRANSFER'
                        AND resolved_at IS NOT NULL
                        AND resolved_by_employee_id IS NOT NULL
                        AND length(btrim(resolution_reason)) > 0
                        AND resolution_transfer_id IS NOT NULL
                        AND resolution_transfer_id <> transfer_id));
            """);
    }
}
