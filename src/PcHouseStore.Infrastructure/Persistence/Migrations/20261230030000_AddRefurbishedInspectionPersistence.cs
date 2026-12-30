using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261230030000_AddRefurbishedInspectionPersistence")]
public partial class AddRefurbishedInspectionPersistence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "refurbished_inspection_checklist",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false).Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                product_category_id = table.Column<long>(type: "bigint", nullable: false),
                version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                items_json = table.Column<string>(type: "jsonb", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_refurbished_inspection_checklist", x => x.id);
                table.UniqueConstraint("ak_refurbished_inspection_checklist_id_company", x => new { x.id, x.company_id });
                table.ForeignKey("fk_refurbished_inspection_checklist_category_company",
                    x => new { x.product_category_id, x.company_id }, "product_category",
                    new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_refurbished_inspection_checklist_company_company_id",
                    x => x.company_id, "company", "id", onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("ck_refurbished_inspection_checklist_version", "length(btrim(version)) BETWEEN 1 AND 80");
                table.CheckConstraint("ck_refurbished_inspection_checklist_items_json", "jsonb_typeof(items_json) = 'array' AND jsonb_array_length(items_json) > 0");
                table.CheckConstraint("ck_refurbished_inspection_checklist_item_shape", "NOT jsonb_path_exists(items_json, '$[*] ? (@.item_id == null || @.name == null || @.required == null)')");
            });

        migrationBuilder.CreateTable(
            name: "refurbished_unit_inspection",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false).Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                refurbished_unit_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                employee_id = table.Column<long>(type: "bigint", nullable: false),
                condition_grade_id = table.Column<long>(type: "bigint", nullable: false),
                functional_test_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                checklist_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                required_item_configuration_snapshot_json = table.Column<string>(type: "jsonb", nullable: false),
                checklist_results_json = table.Column<string>(type: "jsonb", nullable: false),
                known_cosmetic_defects = table.Column<string>(type: "text", nullable: false),
                missing_accessories_json = table.Column<string>(type: "jsonb", nullable: false),
                inspected_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                notes = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_refurbished_unit_inspection", x => x.id);
                table.UniqueConstraint("ak_refurbished_unit_inspection_id_company", x => new { x.id, x.company_id });
                table.ForeignKey("fk_refurbished_unit_inspection_unit_company",
                    x => new { x.refurbished_unit_id, x.company_id }, "refurbished_unit",
                    new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_refurbished_unit_inspection_shop_company",
                    x => new { x.shop_id, x.company_id }, "shop",
                    new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_refurbished_unit_inspection_employee_company",
                    x => new { x.employee_id, x.company_id }, "employee",
                    new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_refurbished_unit_inspection_grade_company",
                    x => new { x.condition_grade_id, x.company_id }, "refurbished_condition_grade",
                    new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("ck_refurbished_unit_inspection_functional_status", "functional_test_status IN ('NOT_TESTED', 'IN_PROGRESS', 'PASSED', 'FAILED')");
                table.CheckConstraint("ck_refurbished_unit_inspection_checklist_version", "length(btrim(checklist_version)) BETWEEN 1 AND 80");
                table.CheckConstraint("ck_refurbished_unit_inspection_required_items_json", "jsonb_typeof(required_item_configuration_snapshot_json) = 'array'");
                table.CheckConstraint("ck_refurbished_unit_inspection_results_json", "jsonb_typeof(checklist_results_json) = 'array'");
                table.CheckConstraint("ck_refurbished_unit_inspection_missing_accessories_json", "jsonb_typeof(missing_accessories_json) = 'array'");
            });

        migrationBuilder.CreateIndex("uq_refurbished_inspection_checklist_category_version",
            "refurbished_inspection_checklist", new[] { "company_id", "product_category_id", "version" }, unique: true);
        migrationBuilder.CreateIndex("uq_refurbished_inspection_checklist_one_active_per_category",
            "refurbished_inspection_checklist", new[] { "company_id", "product_category_id" },
            unique: true, filter: "is_active = TRUE");
        migrationBuilder.CreateIndex("ix_refurbished_unit_inspection_unit_time",
            "refurbished_unit_inspection", new[] { "refurbished_unit_id", "inspected_at", "id" },
            descending: new[] { false, true, true });
        migrationBuilder.CreateIndex("ix_refurbished_unit_inspection_shop_time",
            "refurbished_unit_inspection", new[] { "shop_id", "company_id", "inspected_at" });

        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION validate_refurbished_inspection_checklist_items()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF jsonb_typeof(NEW.items_json) <> 'array' OR jsonb_array_length(NEW.items_json) = 0 THEN
                    RAISE EXCEPTION 'Inspection checklist must contain at least one item' USING ERRCODE = '23514';
                END IF;
                IF EXISTS (
                    SELECT 1 FROM jsonb_array_elements(NEW.items_json) AS item(value)
                    WHERE length(btrim(COALESCE(item.value ->> 'item_id', ''))) = 0
                       OR length(btrim(COALESCE(item.value ->> 'name', ''))) = 0
                       OR COALESCE(item.value ->> 'required', '') NOT IN ('true', 'false')
                       OR COALESCE(item.value ->> 'display_order', '') !~ '^[0-9]+$'
                ) THEN
                    RAISE EXCEPTION 'Inspection checklist item definition is invalid' USING ERRCODE = '23514';
                END IF;
                IF EXISTS (
                    SELECT 1 FROM jsonb_array_elements(NEW.items_json) AS item(value)
                    GROUP BY item.value ->> 'item_id' HAVING count(*) > 1
                ) THEN
                    RAISE EXCEPTION 'Inspection checklist item identifiers must be unique' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END;
            $$;
            CREATE TRIGGER trg_validate_refurbished_inspection_checklist_items
            BEFORE INSERT OR UPDATE OF items_json ON refurbished_inspection_checklist
            FOR EACH ROW EXECUTE FUNCTION validate_refurbished_inspection_checklist_items();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS trg_validate_refurbished_inspection_checklist_items ON refurbished_inspection_checklist;
            DROP FUNCTION IF EXISTS validate_refurbished_inspection_checklist_items();
            """);
        migrationBuilder.DropTable("refurbished_unit_inspection");
        migrationBuilder.DropTable("refurbished_inspection_checklist");
    }
}
