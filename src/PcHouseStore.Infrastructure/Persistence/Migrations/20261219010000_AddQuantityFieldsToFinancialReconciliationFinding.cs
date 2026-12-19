using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261219010000_AddQuantityFieldsToFinancialReconciliationFinding")]
public sealed class AddQuantityFieldsToFinancialReconciliationFinding : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "expected_quantity", table: "financial_reconciliation_finding",
            type: "bigint", nullable: true);
        migrationBuilder.AddColumn<long>(
            name: "observed_quantity", table: "financial_reconciliation_finding",
            type: "bigint", nullable: true);
        migrationBuilder.AlterColumn<string>(
            name: "currency_code", table: "financial_reconciliation_finding",
            type: "character(3)", nullable: true, defaultValue: "EUR",
            oldClrType: typeof(string), oldType: "character(3)", oldDefaultValue: "EUR");
        migrationBuilder.DropCheckConstraint(
            name: "ck_financial_reconciliation_finding_currency",
            table: "financial_reconciliation_finding");
        migrationBuilder.AddCheckConstraint(
            name: "ck_financial_reconciliation_finding_measurement",
            table: "financial_reconciliation_finding",
            sql: "((expected_amount IS NOT NULL AND observed_amount IS NOT NULL AND expected_quantity IS NULL AND observed_quantity IS NULL AND currency_code = 'EUR') OR (expected_amount IS NULL AND observed_amount IS NULL AND expected_quantity IS NOT NULL AND observed_quantity IS NOT NULL AND expected_quantity >= 0 AND observed_quantity >= 0 AND currency_code IS NULL))");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_financial_reconciliation_finding_measurement",
            table: "financial_reconciliation_finding");
        migrationBuilder.DropColumn(name: "expected_quantity", table: "financial_reconciliation_finding");
        migrationBuilder.DropColumn(name: "observed_quantity", table: "financial_reconciliation_finding");
        migrationBuilder.AlterColumn<string>(
            name: "currency_code", table: "financial_reconciliation_finding",
            type: "character(3)", nullable: false, defaultValue: "EUR",
            oldClrType: typeof(string), oldType: "character(3)", oldNullable: true, oldDefaultValue: "EUR");
        migrationBuilder.AddCheckConstraint(
            name: "ck_financial_reconciliation_finding_currency",
            table: "financial_reconciliation_finding", sql: "currency_code = 'EUR'");
    }
}
