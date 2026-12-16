using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261217020000_AddDailyClosingForeignKeyIndexes")]
public partial class AddDailyClosingForeignKeyIndexes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_daily_closing_shop_company",
            table: "daily_closing",
            columns: new[] { "shop_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_daily_closing_opened_by_employee_company",
            table: "daily_closing",
            columns: new[] { "opened_by_employee_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_daily_closing_closed_by_employee_company",
            table: "daily_closing",
            columns: new[] { "closed_by_employee_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_daily_closing_cash_count_closing_scope",
            table: "daily_closing_cash_count",
            columns: new[] { "daily_closing_id", "shop_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_cash_movement_closing_scope",
            table: "cash_movement",
            columns: new[] { "daily_closing_id", "shop_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_cash_movement_employee_company",
            table: "cash_movement",
            columns: new[] { "employee_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_daily_closing_correction_closing_scope",
            table: "daily_closing_correction",
            columns: new[] { "daily_closing_id", "shop_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_daily_closing_correction_employee_company",
            table: "daily_closing_correction",
            columns: new[] { "employee_id", "company_id" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "ix_daily_closing_correction_employee_company", table: "daily_closing_correction");
        migrationBuilder.DropIndex(name: "ix_daily_closing_correction_closing_scope", table: "daily_closing_correction");
        migrationBuilder.DropIndex(name: "ix_cash_movement_employee_company", table: "cash_movement");
        migrationBuilder.DropIndex(name: "ix_cash_movement_closing_scope", table: "cash_movement");
        migrationBuilder.DropIndex(name: "ix_daily_closing_cash_count_closing_scope", table: "daily_closing_cash_count");
        migrationBuilder.DropIndex(name: "ix_daily_closing_closed_by_employee_company", table: "daily_closing");
        migrationBuilder.DropIndex(name: "ix_daily_closing_opened_by_employee_company", table: "daily_closing");
        migrationBuilder.DropIndex(name: "ix_daily_closing_shop_company", table: "daily_closing");
    }
}
