using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261208090000_DisableNewServiceOrderHistoryCorrections")]
public sealed class DisableNewServiceOrderHistoryCorrections : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        """
        CREATE FUNCTION prevent_new_service_order_history_correction()
        RETURNS trigger
        LANGUAGE plpgsql
        AS $$
        BEGIN
            IF NEW.corrects_history_entry_id IS NOT NULL THEN
                RAISE EXCEPTION 'ServiceOrderHistory corrections are disabled; add a new note instead.'
                    USING ERRCODE = '55000';
            END IF;
            RETURN NEW;
        END;
        $$;

        CREATE TRIGGER trg_service_order_history_no_new_corrections
        BEFORE INSERT ON service_order_history
        FOR EACH ROW
        EXECUTE FUNCTION prevent_new_service_order_history_correction();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        """
        DROP TRIGGER IF EXISTS trg_service_order_history_no_new_corrections ON service_order_history;
        DROP FUNCTION IF EXISTS prevent_new_service_order_history_correction();
        """);
}
