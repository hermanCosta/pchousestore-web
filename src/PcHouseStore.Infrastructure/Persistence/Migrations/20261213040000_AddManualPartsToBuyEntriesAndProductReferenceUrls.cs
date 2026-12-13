using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261213040000_AddManualPartsToBuyEntriesAndProductReferenceUrls")]
public partial class AddManualPartsToBuyEntriesAndProductReferenceUrls : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string[]>(
            name: "reference_urls",
            table: "catalog_item",
            type: "text[]",
            nullable: false,
            defaultValueSql: "ARRAY[]::text[]");

        migrationBuilder.CreateTable(
            name: "manual_parts_to_buy_entry",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                product_catalog_item_id = table.Column<long>(type: "bigint", nullable: true),
                description = table.Column<string>(type: "text", nullable: true),
                quantity = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                reference_urls = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "ARRAY[]::text[]"),
                created_by_employee_id = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                updated_by_employee_id = table.Column<long>(type: "bigint", nullable: false),
                updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_manual_parts_to_buy_entry", x => x.id);
                table.UniqueConstraint("ak_manual_parts_to_buy_entry_shop_scope", x => new { x.id, x.shop_id, x.company_id });
                table.CheckConstraint("ck_manual_parts_to_buy_entry_quantity", "quantity > 0");
                table.CheckConstraint(
                    "ck_manual_parts_to_buy_entry_source",
                    "(product_catalog_item_id IS NOT NULL AND description IS NULL AND cardinality(reference_urls) = 0) OR (product_catalog_item_id IS NULL AND description IS NOT NULL AND length(btrim(description)) > 0)");
                table.ForeignKey(
                    name: "fk_manual_parts_to_buy_entry_company_company_id",
                    column: x => x.company_id,
                    principalTable: "company",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_manual_parts_to_buy_entry_shop_shop_id_company_id",
                    columns: x => new { x.shop_id, x.company_id },
                    principalTable: "shop",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_manual_parts_to_buy_entry_catalog_item_product_catalog_item_id_company_id",
                    columns: x => new { x.product_catalog_item_id, x.company_id },
                    principalTable: "catalog_item",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_manual_parts_to_buy_entry_employee_created_by_employee_id_company_id",
                    columns: x => new { x.created_by_employee_id, x.company_id },
                    principalTable: "employee",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_manual_parts_to_buy_entry_employee_updated_by_employee_id_company_id",
                    columns: x => new { x.updated_by_employee_id, x.company_id },
                    principalTable: "employee",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_manual_parts_to_buy_entry_shop_created",
            table: "manual_parts_to_buy_entry",
            columns: new[] { "shop_id", "company_id", "created_at", "id" },
            descending: new[] { false, false, true, true });

        migrationBuilder.CreateIndex(
            name: "ix_manual_parts_to_buy_entry_product_company",
            table: "manual_parts_to_buy_entry",
            columns: new[] { "product_catalog_item_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_manual_parts_to_buy_entry_created_by_company",
            table: "manual_parts_to_buy_entry",
            columns: new[] { "created_by_employee_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_manual_parts_to_buy_entry_updated_by_company",
            table: "manual_parts_to_buy_entry",
            columns: new[] { "updated_by_employee_id", "company_id" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "manual_parts_to_buy_entry");
        migrationBuilder.DropColumn(name: "reference_urls", table: "catalog_item");
    }
}
