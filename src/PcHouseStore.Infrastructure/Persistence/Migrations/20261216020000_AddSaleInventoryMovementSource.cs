using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261216020000_AddSaleInventoryMovementSource")]
public sealed class AddSaleInventoryMovementSource : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "sale_id", table: "inventory_movement", type: "bigint", nullable: true);
        migrationBuilder.AddColumn<long>(
            name: "sale_item_id", table: "inventory_movement", type: "bigint", nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_inventory_movement_sale_scope",
            table: "inventory_movement",
            columns: new[] { "sale_id", "shop_id", "company_id" },
            filter: "sale_id IS NOT NULL");
        migrationBuilder.CreateIndex(
            name: "ix_inventory_movement_sale_item_scope",
            table: "inventory_movement",
            columns: new[] { "sale_item_id", "sale_id", "company_id" },
            filter: "sale_item_id IS NOT NULL");

        migrationBuilder.AddForeignKey(
            name: "FK_inventory_movement_sale_scope",
            table: "inventory_movement",
            columns: new[] { "sale_id", "shop_id", "company_id" },
            principalTable: "sale",
            principalColumns: new[] { "id", "shop_id", "company_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_inventory_movement_sale_item_scope",
            table: "inventory_movement",
            columns: new[] { "sale_item_id", "sale_id", "company_id" },
            principalTable: "sale_item",
            principalColumns: new[] { "id", "sale_id", "company_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddCheckConstraint(
            name: "ck_inventory_movement_sale_source",
            table: "inventory_movement",
            sql: "((movement_kind = 'SALE_CONSUMPTION' AND sale_id IS NOT NULL AND sale_item_id IS NOT NULL) OR (movement_kind <> 'SALE_CONSUMPTION' AND sale_id IS NULL AND sale_item_id IS NULL))");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $block$
            BEGIN
                IF EXISTS (SELECT 1 FROM inventory_movement WHERE sale_id IS NOT NULL) THEN
                    RAISE EXCEPTION 'Cannot remove Sale inventory movement references while Sale consumption movements exist.';
                END IF;
            END;
            $block$;
            """);

        migrationBuilder.DropCheckConstraint(
            name: "ck_inventory_movement_sale_source", table: "inventory_movement");
        migrationBuilder.DropForeignKey(
            name: "FK_inventory_movement_sale_item_scope", table: "inventory_movement");
        migrationBuilder.DropForeignKey(
            name: "FK_inventory_movement_sale_scope", table: "inventory_movement");
        migrationBuilder.DropIndex(
            name: "ix_inventory_movement_sale_item_scope", table: "inventory_movement");
        migrationBuilder.DropIndex(
            name: "ix_inventory_movement_sale_scope", table: "inventory_movement");
        migrationBuilder.DropColumn(name: "sale_item_id", table: "inventory_movement");
        migrationBuilder.DropColumn(name: "sale_id", table: "inventory_movement");
    }
}
