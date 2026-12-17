using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261216040000_RequireServiceDepositTermsSnapshot")]
public sealed class RequireServiceDepositTermsSnapshot : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE service_deposit
                ALTER COLUMN terms_snapshot SET NOT NULL,
                DROP CONSTRAINT ck_service_deposit_target_amount,
                ADD CONSTRAINT ck_service_deposit_target_amount CHECK (target_amount > 0),
                ADD CONSTRAINT ck_service_deposit_terms_snapshot CHECK (length(btrim(terms_snapshot)) > 0);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE service_deposit
                DROP CONSTRAINT ck_service_deposit_terms_snapshot,
                DROP CONSTRAINT ck_service_deposit_target_amount,
                ALTER COLUMN terms_snapshot DROP NOT NULL,
                ADD CONSTRAINT ck_service_deposit_target_amount CHECK (target_amount >= 0);
            """);
    }
}
