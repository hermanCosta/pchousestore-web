using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261215020000_AddSalesPersistence")]
public partial class AddSalesPersistence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "sale",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                customer_id = table.Column<long>(type: "bigint", nullable: false),
                created_by_employee_id = table.Column<long>(type: "bigint", nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "OPEN"),
                currency_code = table.Column<string>(type: "character(3)", nullable: false, defaultValue: "EUR"),
                total = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                delivered_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                delivered_by_employee_id = table.Column<long>(type: "bigint", nullable: true),
                cancelled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                cancelled_by_employee_id = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sale", x => x.id);
                table.UniqueConstraint("ak_sale_id_company", x => new { x.id, x.company_id });
                table.UniqueConstraint("ak_sale_id_shop_company", x => new { x.id, x.shop_id, x.company_id });
                table.CheckConstraint("ck_sale_status", "status IN ('OPEN', 'DELIVERED', 'CANCELLED')");
                table.CheckConstraint("ck_sale_currency", "currency_code = 'EUR'");
                table.CheckConstraint("ck_sale_total", "total >= 0");
                table.CheckConstraint("ck_sale_delivery_state", "(status = 'DELIVERED' AND delivered_at IS NOT NULL AND delivered_by_employee_id IS NOT NULL) OR (status <> 'DELIVERED' AND delivered_at IS NULL AND delivered_by_employee_id IS NULL)");
                table.CheckConstraint("ck_sale_cancellation_state", "(status = 'CANCELLED' AND cancelled_at IS NOT NULL AND cancelled_by_employee_id IS NOT NULL) OR (status <> 'CANCELLED' AND cancelled_at IS NULL AND cancelled_by_employee_id IS NULL)");
                table.ForeignKey("fk_sale_company", x => x.company_id, "company", "id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_sale_shop_company", x => new { x.shop_id, x.company_id }, "shop", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_sale_customer_company", x => new { x.customer_id, x.company_id }, "customer", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_sale_created_by_employee", x => new { x.created_by_employee_id, x.company_id }, "employee", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_sale_delivered_by_employee", x => new { x.delivered_by_employee_id, x.company_id }, "employee", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_sale_cancelled_by_employee", x => new { x.cancelled_by_employee_id, x.company_id }, "employee", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "sale_item",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                sale_id = table.Column<long>(type: "bigint", nullable: false),
                catalog_item_id = table.Column<long>(type: "bigint", nullable: false),
                item_kind_snapshot = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                description_snapshot = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                unit_price = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                line_total = table.Column<decimal>(type: "numeric(19,2)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sale_item", x => x.id);
                table.UniqueConstraint("ak_sale_item_id_sale_company", x => new { x.id, x.sale_id, x.company_id });
                table.CheckConstraint("ck_sale_item_kind", "item_kind_snapshot IN ('PRODUCT', 'SERVICE')");
                table.CheckConstraint("ck_sale_item_quantity", "quantity > 0");
                table.CheckConstraint("ck_sale_item_unit_price", "unit_price >= 0");
                table.CheckConstraint("ck_sale_item_line_total", "line_total >= 0 AND line_total = quantity * unit_price");
                table.CheckConstraint("ck_sale_item_description", "length(btrim(description_snapshot)) > 0");
                table.ForeignKey("fk_sale_item_sale_company", x => new { x.sale_id, x.company_id }, "sale", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_sale_item_catalog_company", x => new { x.catalog_item_id, x.company_id }, "catalog_item", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "sale_event",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                sale_id = table.Column<long>(type: "bigint", nullable: false),
                employee_id = table.Column<long>(type: "bigint", nullable: false),
                event_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                payload_json = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sale_event", x => x.id);
                table.UniqueConstraint("ak_sale_event_scope", x => new { x.id, x.sale_id, x.shop_id, x.company_id });
                table.CheckConstraint("ck_sale_event_type", "length(btrim(event_type)) > 0");
                table.CheckConstraint("ck_sale_event_payload", "jsonb_typeof(payload_json) IS NOT NULL");
                table.ForeignKey("fk_sale_event_sale_scope", x => new { x.sale_id, x.shop_id, x.company_id }, "sale", new[] { "id", "shop_id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_sale_event_shop_company", x => new { x.shop_id, x.company_id }, "shop", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_sale_event_employee_company", x => new { x.employee_id, x.company_id }, "employee", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex("ix_sale_company_id", "sale", "company_id");
        migrationBuilder.CreateIndex("ix_sale_shop_company", "sale", new[] { "shop_id", "company_id" });
        migrationBuilder.CreateIndex("ix_sale_customer_company", "sale", new[] { "customer_id", "company_id" });
        migrationBuilder.CreateIndex("ix_sale_created_by_employee_company", "sale", new[] { "created_by_employee_id", "company_id" });
        migrationBuilder.CreateIndex("ix_sale_delivered_by_employee_company", "sale", new[] { "delivered_by_employee_id", "company_id" });
        migrationBuilder.CreateIndex("ix_sale_cancelled_by_employee_company", "sale", new[] { "cancelled_by_employee_id", "company_id" });
        migrationBuilder.CreateIndex("ix_sale_event_shop_company", "sale_event", new[] { "shop_id", "company_id" });
        migrationBuilder.CreateIndex("ix_sale_shop_status_created", "sale", new[] { "shop_id", "status", "created_at", "id" }, descending: new[] { false, false, true, true });
        migrationBuilder.CreateIndex("ix_sale_item_sale_company", "sale_item", new[] { "sale_id", "company_id" });
        migrationBuilder.CreateIndex("ix_sale_item_catalog_company", "sale_item", new[] { "catalog_item_id", "company_id" });
        migrationBuilder.CreateIndex("ix_sale_event_sale_time", "sale_event", new[] { "sale_id", "shop_id", "company_id", "occurred_at", "id" });
        migrationBuilder.CreateIndex("ix_sale_event_employee_time", "sale_event", new[] { "employee_id", "company_id", "occurred_at" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "sale_event");
        migrationBuilder.DropTable(name: "sale_item");
        migrationBuilder.DropTable(name: "sale");
    }
}
