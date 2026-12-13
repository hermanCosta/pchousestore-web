using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

public partial class AddServicePartRequirements : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "service_part_requirement",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false).Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                service_order_id = table.Column<long>(type: "bigint", nullable: false),
                service_order_item_id = table.Column<long>(type: "bigint", nullable: false),
                product_catalog_item_id = table.Column<long>(type: "bigint", nullable: false),
                source_item_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "PRODUCT"),
                required_quantity = table.Column<int>(type: "integer", nullable: false),
                blocks_work = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "OPEN"),
                created_by_employee_id = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                cancelled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_service_part_requirement", x => x.id);
                table.UniqueConstraint("ak_service_part_requirement_order_shop_scope", x => new { x.id, x.service_order_id, x.shop_id, x.company_id });
                table.CheckConstraint("ck_service_part_requirement_product_source", "source_item_type = 'PRODUCT'");
                table.CheckConstraint("ck_service_part_requirement_quantity", "required_quantity > 0");
                table.CheckConstraint("ck_service_part_requirement_status", "status IN ('OPEN', 'PARTIALLY_RESERVED', 'RESERVED', 'CANCELLED')");
                table.CheckConstraint("ck_service_part_requirement_cancelled", "(status = 'CANCELLED' AND cancelled_at IS NOT NULL) OR (status <> 'CANCELLED' AND cancelled_at IS NULL)");
                table.ForeignKey("FK_service_part_requirement_service_order_scope", x => new { x.service_order_id, x.company_id }, "service_order", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_service_part_requirement_shop_scope", x => new { x.shop_id, x.company_id }, "shop", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_service_part_requirement_employee_company", x => new { x.created_by_employee_id, x.company_id }, "employee", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_service_part_requirement_service_order_item_product", x => new { x.service_order_item_id, x.service_order_id, x.company_id, x.product_catalog_item_id, x.source_item_type }, "service_order_item", new[] { "id", "service_order_id", "company_id", "catalog_item_id", "item_type" }, onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("uq_service_part_requirement_order_item", "service_part_requirement", new[] { "service_order_item_id" }, unique: true);
        migrationBuilder.CreateIndex("ix_service_part_requirement_shop_status_time", "service_part_requirement", new[] { "shop_id", "company_id", "status", "created_at", "id" }, descending: new[] { false, false, false, true, true });
        migrationBuilder.CreateIndex("ix_service_part_requirement_product_shop_status", "service_part_requirement", new[] { "product_catalog_item_id", "shop_id", "company_id", "status" });
        migrationBuilder.CreateIndex("ix_service_part_requirement_order_scope", "service_part_requirement", new[] { "service_order_id", "company_id", "shop_id" });
        migrationBuilder.CreateIndex("ix_service_part_requirement_employee_company", "service_part_requirement", new[] { "created_by_employee_id", "company_id" });
        migrationBuilder.CreateIndex("ix_service_part_requirement_source_item", "service_part_requirement", new[] { "service_order_item_id", "service_order_id", "company_id", "product_catalog_item_id", "source_item_type" });
        migrationBuilder.Sql("CREATE FUNCTION validate_service_part_requirement() RETURNS trigger LANGUAGE plpgsql AS $function$ DECLARE current_shop_id bigint; source_quantity integer; source_removed_at timestamptz; committed_requirement_quantity bigint; BEGIN IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ServicePartRequirement records cannot be deleted.' USING ERRCODE = '55000'; ELSIF TG_OP = 'INSERT' THEN SELECT shop_id INTO current_shop_id FROM service_order WHERE id = NEW.service_order_id AND company_id = NEW.company_id FOR UPDATE; IF NOT FOUND OR current_shop_id <> NEW.shop_id THEN RAISE EXCEPTION 'Requirement Shop must match the ServiceOrder current Shop.' USING ERRCODE = '23514', CONSTRAINT = 'ck_service_part_requirement_order_shop'; END IF; SELECT quantity, removed_at INTO source_quantity, source_removed_at FROM service_order_item WHERE id = NEW.service_order_item_id AND service_order_id = NEW.service_order_id AND company_id = NEW.company_id AND catalog_item_id = NEW.product_catalog_item_id AND item_type = 'PRODUCT' FOR UPDATE; IF NOT FOUND OR source_removed_at IS NOT NULL THEN RAISE EXCEPTION 'Requirement source must be an active Product ServiceOrderItem.' USING ERRCODE = '23514', CONSTRAINT = 'ck_service_part_requirement_source_product'; END IF; IF NEW.required_quantity > source_quantity THEN RAISE EXCEPTION 'Required quantity cannot exceed source ServiceOrderItem quantity.' USING ERRCODE = '23514', CONSTRAINT = 'ck_service_part_requirement_source_quantity'; END IF; IF NEW.status <> 'OPEN' OR NEW.cancelled_at IS NOT NULL THEN RAISE EXCEPTION 'New requirements must start OPEN.' USING ERRCODE = '23514', CONSTRAINT = 'ck_service_part_requirement_initial_state'; END IF; RETURN NEW; END IF; IF ROW(NEW.id, NEW.company_id, NEW.shop_id, NEW.service_order_id, NEW.service_order_item_id, NEW.product_catalog_item_id, NEW.source_item_type, NEW.created_by_employee_id, NEW.created_at) IS DISTINCT FROM ROW(OLD.id, OLD.company_id, OLD.shop_id, OLD.service_order_id, OLD.service_order_item_id, OLD.product_catalog_item_id, OLD.source_item_type, OLD.created_by_employee_id, OLD.created_at) THEN RAISE EXCEPTION 'ServicePartRequirement identity and source attribution are immutable.' USING ERRCODE = '55000'; END IF; SELECT quantity, removed_at INTO source_quantity, source_removed_at FROM service_order_item WHERE id = NEW.service_order_item_id AND service_order_id = NEW.service_order_id AND company_id = NEW.company_id AND catalog_item_id = NEW.product_catalog_item_id AND item_type = 'PRODUCT' FOR UPDATE; IF NOT FOUND OR source_removed_at IS NOT NULL THEN RAISE EXCEPTION 'Requirement source must remain an active Product ServiceOrderItem.' USING ERRCODE = '23514', CONSTRAINT = 'ck_service_part_requirement_source_product'; END IF; IF NEW.required_quantity > source_quantity THEN RAISE EXCEPTION 'Required quantity cannot exceed source ServiceOrderItem quantity.' USING ERRCODE = '23514', CONSTRAINT = 'ck_service_part_requirement_source_quantity'; END IF; SELECT COALESCE(SUM(quantity_reserved::bigint - quantity_released::bigint), 0) INTO committed_requirement_quantity FROM inventory_reservation_line WHERE service_order_item_id = NEW.service_order_item_id; IF committed_requirement_quantity > NEW.required_quantity THEN RAISE EXCEPTION 'Required quantity cannot be reduced below already reserved or consumed quantity.' USING ERRCODE = '23514', CONSTRAINT = 'ck_service_part_requirement_reserved_quantity'; END IF; IF OLD.status = 'CANCELLED' OR (NEW.status = 'CANCELLED' AND NEW.cancelled_at IS NULL) OR (NEW.status <> 'CANCELLED' AND NEW.cancelled_at IS NOT NULL) THEN RAISE EXCEPTION 'Cancelled requirements are terminal and cancellation timestamps must match status.' USING ERRCODE = '23514', CONSTRAINT = 'ck_service_part_requirement_status_transition'; END IF; IF NEW.status = 'CANCELLED' AND EXISTS (SELECT 1 FROM inventory_reservation_line WHERE service_order_item_id = NEW.service_order_item_id AND quantity_reserved::bigint - quantity_consumed::bigint - quantity_released::bigint > 0) THEN RAISE EXCEPTION 'Release active reservations before cancelling a part requirement.' USING ERRCODE = '23514', CONSTRAINT = 'ck_service_part_requirement_active_reservations'; END IF; RETURN NEW; END; $function$; CREATE TRIGGER trg_service_part_requirement_validate BEFORE INSERT OR UPDATE OR DELETE ON service_part_requirement FOR EACH ROW EXECUTE FUNCTION validate_service_part_requirement();");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_service_part_requirement_validate ON service_part_requirement; DROP FUNCTION IF EXISTS validate_service_part_requirement();");
        migrationBuilder.DropTable(name: "service_part_requirement");
    }
}
