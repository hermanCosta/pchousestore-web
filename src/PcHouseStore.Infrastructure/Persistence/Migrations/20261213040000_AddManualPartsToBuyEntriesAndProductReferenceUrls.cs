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
        migrationBuilder.CreateTable(
            name: "product_external_reference",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                product_catalog_item_id = table.Column<long>(type: "bigint", nullable: false),
                url = table.Column<string>(type: "text", nullable: false),
                sort_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_product_external_reference", x => x.id);
                table.CheckConstraint("ck_product_external_reference_sort_order", "sort_order >= 0");
                table.CheckConstraint("ck_product_external_reference_url", "length(btrim(url)) > 0");
                table.ForeignKey(
                    name: "fk_product_external_reference_catalog_item",
                    columns: x => new { x.product_catalog_item_id, x.company_id },
                    principalTable: "catalog_item",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "manual_part_to_buy",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                product_catalog_item_id = table.Column<long>(type: "bigint", nullable: true),
                description = table.Column<string>(type: "text", nullable: true),
                quantity = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                created_by_employee_id = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                updated_by_employee_id = table.Column<long>(type: "bigint", nullable: false),
                updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_manual_part_to_buy", x => x.id);
                table.UniqueConstraint("ak_manual_part_to_buy_shop_scope", x => new { x.id, x.shop_id, x.company_id });
                table.CheckConstraint("ck_manual_part_to_buy_quantity", "quantity > 0");
                table.CheckConstraint(
                    "ck_manual_part_to_buy_source",
                    "(product_catalog_item_id IS NOT NULL AND description IS NULL) OR (product_catalog_item_id IS NULL AND description IS NOT NULL AND length(btrim(description)) > 0)");
                table.ForeignKey(
                    name: "fk_manual_part_to_buy_company",
                    column: x => x.company_id,
                    principalTable: "company",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_manual_part_to_buy_shop",
                    columns: x => new { x.shop_id, x.company_id },
                    principalTable: "shop",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_manual_part_to_buy_product_company",
                    columns: x => new { x.product_catalog_item_id, x.company_id },
                    principalTable: "catalog_item",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_manual_part_to_buy_created_by",
                    columns: x => new { x.created_by_employee_id, x.company_id },
                    principalTable: "employee",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_manual_part_to_buy_updated_by",
                    columns: x => new { x.updated_by_employee_id, x.company_id },
                    principalTable: "employee",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "manual_part_to_buy_reference",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                manual_part_to_buy_id = table.Column<long>(type: "bigint", nullable: false),
                url = table.Column<string>(type: "text", nullable: false),
                sort_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_manual_part_to_buy_reference", x => x.id);
                table.CheckConstraint("ck_manual_part_to_buy_reference_sort_order", "sort_order >= 0");
                table.CheckConstraint("ck_manual_part_to_buy_reference_url", "length(btrim(url)) > 0");
                table.ForeignKey(
                    name: "fk_manual_part_to_buy_reference_entry",
                    columns: x => new { x.manual_part_to_buy_id, x.shop_id, x.company_id },
                    principalTable: "manual_part_to_buy",
                    principalColumns: new[] { "id", "shop_id", "company_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_product_external_reference_product_order",
            table: "product_external_reference",
            columns: new[] { "product_catalog_item_id", "company_id", "sort_order", "id" });

        migrationBuilder.CreateIndex(
            name: "ix_manual_part_to_buy_shop_created",
            table: "manual_part_to_buy",
            columns: new[] { "shop_id", "company_id", "created_at", "id" },
            descending: new[] { false, false, true, true });
        migrationBuilder.CreateIndex(
            name: "ix_manual_part_to_buy_product_company",
            table: "manual_part_to_buy",
            columns: new[] { "product_catalog_item_id", "company_id" });
        migrationBuilder.CreateIndex(
            name: "ix_manual_part_to_buy_created_by_company",
            table: "manual_part_to_buy",
            columns: new[] { "created_by_employee_id", "company_id" });
        migrationBuilder.CreateIndex(
            name: "ix_manual_part_to_buy_updated_by_company",
            table: "manual_part_to_buy",
            columns: new[] { "updated_by_employee_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_manual_part_to_buy_company",
            table: "manual_part_to_buy",
            column: "company_id");


        migrationBuilder.CreateIndex(
            name: "ix_manual_part_to_buy_reference_entry_order",
            table: "manual_part_to_buy_reference",
            columns: new[] { "manual_part_to_buy_id", "shop_id", "company_id", "sort_order", "id" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "manual_part_to_buy_reference");
        migrationBuilder.DropTable(name: "manual_part_to_buy");
        migrationBuilder.DropTable(name: "product_external_reference");
    }
}
