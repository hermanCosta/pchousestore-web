using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRefurbishedPersistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "product_attribute_definition",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    product_category_id = table.Column<long>(type: "bigint", nullable: false),
                    code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    data_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    unit_of_measure = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    validation_json = table.Column<string>(type: "jsonb", nullable: true),
                    allowed_options_json = table.Column<string>(type: "jsonb", nullable: true),
                    display_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    is_required = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_attribute_definition", x => x.id);
                    table.UniqueConstraint("ak_product_attribute_definition_category_scope", x => new { x.id, x.company_id, x.product_category_id });
                    table.UniqueConstraint("ak_product_attribute_definition_id_company", x => new { x.id, x.company_id });
                    table.CheckConstraint("ck_product_attribute_definition_allowed_options_json", "allowed_options_json IS NULL OR jsonb_typeof(allowed_options_json) = 'array'");
                    table.CheckConstraint("ck_product_attribute_definition_data_type", "data_type IN ('TEXT', 'NUMBER', 'BOOLEAN', 'DATE', 'OPTION')");
                    table.CheckConstraint("ck_product_attribute_definition_display_order", "display_order >= 0");
                    table.CheckConstraint("ck_product_attribute_definition_option_values", "(data_type = 'OPTION' AND allowed_options_json IS NOT NULL) OR (data_type <> 'OPTION' AND allowed_options_json IS NULL)");
                    table.CheckConstraint("ck_product_attribute_definition_validation_json", "validation_json IS NULL OR jsonb_typeof(validation_json) = 'object'");
                    table.ForeignKey(
                        name: "FK_product_attribute_definition_company_company_id",
                        column: x => x.company_id,
                        principalTable: "company",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_product_attribute_definition_category_company",
                        columns: x => new { x.product_category_id, x.company_id },
                        principalTable: "product_category",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_condition_grade",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    code = table.Column<string>(type: "character varying(1)", maxLength: 1, nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refurbished_condition_grade", x => x.id);
                    table.UniqueConstraint("ak_refurbished_condition_grade_id_company", x => new { x.id, x.company_id });
                    table.CheckConstraint("ck_refurbished_condition_grade_code", "code IN ('A', 'B', 'C')");
                    table.ForeignKey(
                        name: "FK_refurbished_condition_grade_company_company_id",
                        column: x => x.company_id,
                        principalTable: "company",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_inspection_checklist",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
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
                    table.PrimaryKey("PK_refurbished_inspection_checklist", x => x.id);
                    table.UniqueConstraint("ak_refurbished_inspection_checklist_id_company", x => new { x.id, x.company_id });
                    table.CheckConstraint("ck_refurbished_inspection_checklist_item_shape", "NOT jsonb_path_exists(items_json, '$[*] ? (@.item_id == null || @.name == null || @.required == null)')");
                    table.CheckConstraint("ck_refurbished_inspection_checklist_items_json", "jsonb_typeof(items_json) = 'array' AND jsonb_array_length(items_json) > 0");
                    table.CheckConstraint("ck_refurbished_inspection_checklist_version", "length(btrim(version)) BETWEEN 1 AND 80");
                    table.ForeignKey(
                        name: "FK_refurbished_inspection_checklist_company_company_id",
                        column: x => x.company_id,
                        principalTable: "company",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_inspection_checklist_category_company",
                        columns: x => new { x.product_category_id, x.company_id },
                        principalTable: "product_category",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_unit_asset_code_counter",
                columns: table => new
                {
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    next_number = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refurbished_unit_asset_code_counter", x => x.company_id);
                    table.CheckConstraint("ck_refurbished_unit_asset_code_counter_next_number", "next_number > 0");
                    table.ForeignKey(
                        name: "FK_refurbished_unit_asset_code_counter_company_company_id",
                        column: x => x.company_id,
                        principalTable: "company",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stored_image",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    content_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false),
                    sha256 = table.Column<byte[]>(type: "bytea", nullable: false),
                    length_bytes = table.Column<long>(type: "bigint", nullable: false),
                    uploaded_by_employee_id = table.Column<long>(type: "bigint", nullable: false),
                    uploaded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stored_image", x => x.id);
                    table.UniqueConstraint("ak_stored_image_id_company", x => new { x.id, x.company_id });
                    table.CheckConstraint("ck_stored_image_content_type", "content_type IN ('image/jpeg', 'image/png', 'image/webp')");
                    table.CheckConstraint("ck_stored_image_length", "length_bytes BETWEEN 1 AND 5242880 AND length(content) = length_bytes");
                    table.CheckConstraint("ck_stored_image_sha256", "octet_length(sha256) = 32");
                    table.ForeignKey(
                        name: "FK_stored_image_company_company_id",
                        column: x => x.company_id,
                        principalTable: "company",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stored_image_uploaded_by_employee_company",
                        columns: x => new { x.uploaded_by_employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_unit",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    product_catalog_item_id = table.Column<long>(type: "bigint", nullable: false),
                    is_serialized_unit_product = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    current_shop_id = table.Column<long>(type: "bigint", nullable: true),
                    asset_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    manufacturer_name_normalized = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    serial_number_normalized = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    brand = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    model = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    acquisition_source = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    acquisition_reference = table.Column<string>(type: "text", nullable: true),
                    acquisition_notes = table.Column<string>(type: "text", nullable: true),
                    condition_grade_id = table.Column<long>(type: "bigint", nullable: false),
                    functional_test_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "NOT_TESTED"),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "AVAILABLE"),
                    description = table.Column<string>(type: "text", nullable: true),
                    known_cosmetic_defects = table.Column<string>(type: "text", nullable: true),
                    acquisition_date = table.Column<DateOnly>(type: "date", nullable: false),
                    acquisition_cost = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    sale_price = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refurbished_unit", x => x.id);
                    table.UniqueConstraint("ak_refurbished_unit_id_company", x => new { x.id, x.company_id });
                    table.UniqueConstraint("ak_refurbished_unit_id_company_product", x => new { x.id, x.company_id, x.product_catalog_item_id });
                    table.CheckConstraint("ck_refurbished_unit_acquisition_cost", "acquisition_cost >= 0");
                    table.CheckConstraint("ck_refurbished_unit_asset_code", "asset_code ~ '^refurb-[0-9]{6,}$'");
                    table.CheckConstraint("ck_refurbished_unit_brand_model", "length(btrim(brand)) > 0 AND length(btrim(model)) > 0");
                    table.CheckConstraint("ck_refurbished_unit_current_shop_status", "((status IN ('AVAILABLE', 'RESERVED', 'QUARANTINED')) AND current_shop_id IS NOT NULL) OR ((status IN ('IN_TRANSIT', 'SOLD', 'DISPOSED')) AND current_shop_id IS NULL)");
                    table.CheckConstraint("ck_refurbished_unit_functional_test_status", "functional_test_status IN ('NOT_TESTED', 'IN_PROGRESS', 'PASSED', 'FAILED')");
                    table.CheckConstraint("ck_refurbished_unit_sale_price", "sale_price >= 0");
                    table.CheckConstraint("ck_refurbished_unit_serial_identity", "(manufacturer_name_normalized IS NULL OR length(btrim(manufacturer_name_normalized)) > 0) AND (serial_number_normalized IS NULL OR length(btrim(serial_number_normalized)) > 0)");
                    table.CheckConstraint("ck_refurbished_unit_serialized_product", "is_serialized_unit_product = TRUE");
                    table.CheckConstraint("ck_refurbished_unit_status", "status IN ('AVAILABLE', 'RESERVED', 'IN_TRANSIT', 'SOLD', 'QUARANTINED', 'DISPOSED')");
                    table.CheckConstraint("ck_refurbished_unit_version", "version > 0");
                    table.ForeignKey(
                        name: "FK_refurbished_unit_company_company_id",
                        column: x => x.company_id,
                        principalTable: "company",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_condition_grade_company",
                        columns: x => new { x.condition_grade_id, x.company_id },
                        principalTable: "refurbished_condition_grade",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_current_shop_company",
                        columns: x => new { x.current_shop_id, x.company_id },
                        principalTable: "shop",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_serialized_catalog_item",
                        columns: x => new { x.product_catalog_item_id, x.company_id, x.is_serialized_unit_product },
                        principalTable: "catalog_item",
                        principalColumns: new[] { "id", "company_id", "is_serialized_unit_product" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_unit_accessory",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    refurbished_unit_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "INCLUDED"),
                    notes = table.Column<string>(type: "text", nullable: true),
                    display_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refurbished_unit_accessory", x => x.id);
                    table.UniqueConstraint("ak_refurbished_unit_accessory_id_company", x => new { x.id, x.company_id });
                    table.CheckConstraint("ck_refurbished_unit_accessory_display_order", "display_order >= 0");
                    table.CheckConstraint("ck_refurbished_unit_accessory_name", "length(btrim(name)) BETWEEN 1 AND 160");
                    table.CheckConstraint("ck_refurbished_unit_accessory_status", "status IN ('INCLUDED', 'MISSING')");
                    table.ForeignKey(
                        name: "fk_refurbished_unit_accessory_unit_company",
                        columns: x => new { x.refurbished_unit_id, x.company_id },
                        principalTable: "refurbished_unit",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_unit_acquisition_cost_history",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    refurbished_unit_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    previous_amount = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: true),
                    new_amount = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    recorded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refurbished_unit_acquisition_cost_history", x => x.id);
                    table.CheckConstraint("ck_refurbished_unit_acquisition_cost_history_amounts", "new_amount >= 0 AND (previous_amount IS NULL OR previous_amount >= 0)");
                    table.CheckConstraint("ck_refurbished_unit_acquisition_cost_history_reason", "previous_amount IS NULL OR (reason IS NOT NULL AND length(btrim(reason)) BETWEEN 1 AND 500)");
                    table.ForeignKey(
                        name: "fk_refurbished_unit_acquisition_cost_history_employee_company",
                        columns: x => new { x.employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_acquisition_cost_history_unit_company",
                        columns: x => new { x.refurbished_unit_id, x.company_id },
                        principalTable: "refurbished_unit",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_unit_attribute_value",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    refurbished_unit_id = table.Column<long>(type: "bigint", nullable: false),
                    product_attribute_definition_id = table.Column<long>(type: "bigint", nullable: false),
                    text_value = table.Column<string>(type: "text", nullable: true),
                    number_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    boolean_value = table.Column<bool>(type: "boolean", nullable: true),
                    date_value = table.Column<DateOnly>(type: "date", nullable: true),
                    option_value = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refurbished_unit_attribute_value", x => x.id);
                    table.UniqueConstraint("ak_refurbished_unit_attribute_value_id_company", x => new { x.id, x.company_id });
                    table.CheckConstraint("ck_refurbished_unit_attribute_value_exactly_one_type", "num_nonnulls(text_value, number_value, boolean_value, date_value, option_value) = 1");
                    table.CheckConstraint("ck_refurbished_unit_attribute_value_option", "option_value IS NULL OR length(btrim(option_value)) > 0");
                    table.CheckConstraint("ck_refurbished_unit_attribute_value_text", "text_value IS NULL OR length(btrim(text_value)) > 0");
                    table.ForeignKey(
                        name: "fk_refurbished_unit_attribute_value_definition_company",
                        columns: x => new { x.product_attribute_definition_id, x.company_id },
                        principalTable: "product_attribute_definition",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_attribute_value_unit_company",
                        columns: x => new { x.refurbished_unit_id, x.company_id },
                        principalTable: "refurbished_unit",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_unit_event",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    refurbished_unit_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    event_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    before_json = table.Column<string>(type: "jsonb", nullable: true),
                    after_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refurbished_unit_event", x => x.id);
                    table.UniqueConstraint("ak_refurbished_unit_event_id_company", x => new { x.id, x.company_id });
                    table.CheckConstraint("ck_refurbished_unit_event_after_json", "after_json IS NULL OR jsonb_typeof(after_json) IS NOT NULL");
                    table.CheckConstraint("ck_refurbished_unit_event_before_json", "before_json IS NULL OR jsonb_typeof(before_json) IS NOT NULL");
                    table.CheckConstraint("ck_refurbished_unit_event_reason", "length(btrim(reason)) BETWEEN 1 AND 500");
                    table.CheckConstraint("ck_refurbished_unit_event_type", "event_type IN ('REGISTERED', 'FIELD_CORRECTED', 'DISPOSED')");
                    table.ForeignKey(
                        name: "fk_refurbished_unit_event_employee_company",
                        columns: x => new { x.employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_event_unit_company",
                        columns: x => new { x.refurbished_unit_id, x.company_id },
                        principalTable: "refurbished_unit",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_unit_image",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    refurbished_unit_id = table.Column<long>(type: "bigint", nullable: false),
                    original_stored_image_id = table.Column<long>(type: "bigint", nullable: false),
                    processed_stored_image_id = table.Column<long>(type: "bigint", nullable: false),
                    display_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    added_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refurbished_unit_image", x => x.id);
                    table.UniqueConstraint("ak_refurbished_unit_image_id_company", x => new { x.id, x.company_id });
                    table.CheckConstraint("ck_refurbished_unit_image_display_order", "display_order >= 0");
                    table.CheckConstraint("ck_refurbished_unit_image_distinct_representations", "original_stored_image_id <> processed_stored_image_id");
                    table.ForeignKey(
                        name: "fk_refurbished_unit_image_original_stored_image_company",
                        columns: x => new { x.original_stored_image_id, x.company_id },
                        principalTable: "stored_image",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_image_processed_stored_image_company",
                        columns: x => new { x.processed_stored_image_id, x.company_id },
                        principalTable: "stored_image",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_image_unit_company",
                        columns: x => new { x.refurbished_unit_id, x.company_id },
                        principalTable: "refurbished_unit",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_unit_inspection",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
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
                    table.PrimaryKey("PK_refurbished_unit_inspection", x => x.id);
                    table.UniqueConstraint("ak_refurbished_unit_inspection_id_company", x => new { x.id, x.company_id });
                    table.CheckConstraint("ck_refurbished_unit_inspection_checklist_version", "length(btrim(checklist_version)) BETWEEN 1 AND 80");
                    table.CheckConstraint("ck_refurbished_unit_inspection_functional_status", "functional_test_status IN ('NOT_TESTED', 'IN_PROGRESS', 'PASSED', 'FAILED')");
                    table.CheckConstraint("ck_refurbished_unit_inspection_missing_accessories_json", "jsonb_typeof(missing_accessories_json) = 'array'");
                    table.CheckConstraint("ck_refurbished_unit_inspection_required_items_json", "jsonb_typeof(required_item_configuration_snapshot_json) = 'array'");
                    table.CheckConstraint("ck_refurbished_unit_inspection_results_json", "jsonb_typeof(checklist_results_json) = 'array'");
                    table.ForeignKey(
                        name: "fk_refurbished_unit_inspection_employee_company",
                        columns: x => new { x.employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_inspection_grade_company",
                        columns: x => new { x.condition_grade_id, x.company_id },
                        principalTable: "refurbished_condition_grade",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_inspection_shop_company",
                        columns: x => new { x.shop_id, x.company_id },
                        principalTable: "shop",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_inspection_unit_company",
                        columns: x => new { x.refurbished_unit_id, x.company_id },
                        principalTable: "refurbished_unit",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refurbished_unit_sale_price_history",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    refurbished_unit_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    previous_amount = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: true),
                    new_amount = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    recorded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refurbished_unit_sale_price_history", x => x.id);
                    table.CheckConstraint("ck_refurbished_unit_sale_price_history_amounts", "new_amount >= 0 AND (previous_amount IS NULL OR previous_amount >= 0)");
                    table.CheckConstraint("ck_refurbished_unit_sale_price_history_reason", "previous_amount IS NULL OR length(btrim(reason)) BETWEEN 1 AND 500");
                    table.ForeignKey(
                        name: "fk_refurbished_unit_sale_price_history_employee_company",
                        columns: x => new { x.employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refurbished_unit_sale_price_history_unit_company",
                        columns: x => new { x.refurbished_unit_id, x.company_id },
                        principalTable: "refurbished_unit",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_product_attribute_definition_category_order",
                table: "product_attribute_definition",
                columns: new[] { "company_id", "product_category_id", "is_active", "display_order" });

            migrationBuilder.CreateIndex(
                name: "IX_product_attribute_definition_product_category_id_company_id",
                table: "product_attribute_definition",
                columns: new[] { "product_category_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "uq_product_attribute_definition_category_code",
                table: "product_attribute_definition",
                columns: new[] { "company_id", "product_category_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_refurbished_condition_grade_company_code",
                table: "refurbished_condition_grade",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_inspection_checklist_product_category_id_compan~",
                table: "refurbished_inspection_checklist",
                columns: new[] { "product_category_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "uq_refurbished_inspection_checklist_category_version",
                table: "refurbished_inspection_checklist",
                columns: new[] { "company_id", "product_category_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_refurbished_inspection_checklist_one_active_per_category",
                table: "refurbished_inspection_checklist",
                columns: new[] { "company_id", "product_category_id" },
                unique: true,
                filter: "is_active = TRUE");

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_company_shop_status",
                table: "refurbished_unit",
                columns: new[] { "company_id", "current_shop_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_company_status_id",
                table: "refurbished_unit",
                columns: new[] { "company_id", "status", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_condition_grade_id_company_id",
                table: "refurbished_unit",
                columns: new[] { "condition_grade_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_current_shop_id_company_id",
                table: "refurbished_unit",
                columns: new[] { "current_shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_product_catalog_item_id_company_id_is_seri~",
                table: "refurbished_unit",
                columns: new[] { "product_catalog_item_id", "company_id", "is_serialized_unit_product" });

            migrationBuilder.CreateIndex(
                name: "uq_refurbished_unit_company_asset_code",
                table: "refurbished_unit",
                columns: new[] { "company_id", "asset_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_refurbished_unit_company_manufacturer_serial",
                table: "refurbished_unit",
                columns: new[] { "company_id", "manufacturer_name_normalized", "serial_number_normalized" },
                unique: true,
                filter: "manufacturer_name_normalized IS NOT NULL AND manufacturer_name_normalized <> '' AND serial_number_normalized IS NOT NULL AND serial_number_normalized <> ''");

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_accessory_refurbished_unit_id_company_id",
                table: "refurbished_unit_accessory",
                columns: new[] { "refurbished_unit_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_accessory_unit_order",
                table: "refurbished_unit_accessory",
                columns: new[] { "refurbished_unit_id", "display_order", "id" });

            migrationBuilder.CreateIndex(
                name: "uq_refurbished_unit_accessory_unit_name",
                table: "refurbished_unit_accessory",
                columns: new[] { "refurbished_unit_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_acquisition_cost_history_employee_id_compa~",
                table: "refurbished_unit_acquisition_cost_history",
                columns: new[] { "employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_acquisition_cost_history_refurbished_unit_~",
                table: "refurbished_unit_acquisition_cost_history",
                columns: new[] { "refurbished_unit_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_acquisition_cost_history_unit_time",
                table: "refurbished_unit_acquisition_cost_history",
                columns: new[] { "refurbished_unit_id", "recorded_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_attribute_value_definition_company",
                table: "refurbished_unit_attribute_value",
                columns: new[] { "product_attribute_definition_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_attribute_value_refurbished_unit_id_compan~",
                table: "refurbished_unit_attribute_value",
                columns: new[] { "refurbished_unit_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "uq_refurbished_unit_attribute_value_unit_definition",
                table: "refurbished_unit_attribute_value",
                columns: new[] { "refurbished_unit_id", "product_attribute_definition_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_event_employee_time",
                table: "refurbished_unit_event",
                columns: new[] { "employee_id", "company_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_event_refurbished_unit_id_company_id",
                table: "refurbished_unit_event",
                columns: new[] { "refurbished_unit_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_event_unit_time",
                table: "refurbished_unit_event",
                columns: new[] { "refurbished_unit_id", "occurred_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_image_original_stored_image_id_company_id",
                table: "refurbished_unit_image",
                columns: new[] { "original_stored_image_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_image_processed_stored_image_id_company_id",
                table: "refurbished_unit_image",
                columns: new[] { "processed_stored_image_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_image_refurbished_unit_id_company_id",
                table: "refurbished_unit_image",
                columns: new[] { "refurbished_unit_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_image_unit_order",
                table: "refurbished_unit_image",
                columns: new[] { "refurbished_unit_id", "display_order", "id" });

            migrationBuilder.CreateIndex(
                name: "uq_refurbished_unit_image_original_stored_image",
                table: "refurbished_unit_image",
                column: "original_stored_image_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_refurbished_unit_image_processed_stored_image",
                table: "refurbished_unit_image",
                column: "processed_stored_image_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_inspection_condition_grade_id_company_id",
                table: "refurbished_unit_inspection",
                columns: new[] { "condition_grade_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_inspection_employee_id_company_id",
                table: "refurbished_unit_inspection",
                columns: new[] { "employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_inspection_refurbished_unit_id_company_id",
                table: "refurbished_unit_inspection",
                columns: new[] { "refurbished_unit_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_inspection_shop_time",
                table: "refurbished_unit_inspection",
                columns: new[] { "shop_id", "company_id", "inspected_at" });

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_inspection_unit_time",
                table: "refurbished_unit_inspection",
                columns: new[] { "refurbished_unit_id", "inspected_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_sale_price_history_employee_id_company_id",
                table: "refurbished_unit_sale_price_history",
                columns: new[] { "employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_refurbished_unit_sale_price_history_refurbished_unit_id_com~",
                table: "refurbished_unit_sale_price_history",
                columns: new[] { "refurbished_unit_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_refurbished_unit_sale_price_history_unit_time",
                table: "refurbished_unit_sale_price_history",
                columns: new[] { "refurbished_unit_id", "recorded_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stored_image_company_sha256",
                table: "stored_image",
                columns: new[] { "company_id", "sha256" });

            migrationBuilder.CreateIndex(
                name: "IX_stored_image_uploaded_by_employee_id_company_id",
                table: "stored_image",
                columns: new[] { "uploaded_by_employee_id", "company_id" });
            migrationBuilder.Sql("""
      CREATE OR REPLACE FUNCTION validate_refurbished_inspection_checklist_items()
      RETURNS trigger
      LANGUAGE plpgsql
      AS $$
      BEGIN
          IF jsonb_typeof(NEW.items_json) <> 'array' OR jsonb_array_length(NEW.items_json) = 0 THEN
              RAISE EXCEPTION 'Inspection checklist must contain at least one item'
                  USING ERRCODE = '23514';
          END IF;
          IF EXISTS (
              SELECT 1 FROM jsonb_array_elements(NEW.items_json) AS item(value)
              WHERE length(btrim(COALESCE(item.value ->> 'item_id', ''))) = 0
                 OR length(btrim(COALESCE(item.value ->> 'name', ''))) = 0
                 OR COALESCE(item.value ->> 'required', '') NOT IN ('true', 'false')
                 OR COALESCE(item.value ->> 'display_order', '') !~ '^[0-9]+$'
          ) THEN
              RAISE EXCEPTION 'Inspection checklist item definition is invalid'
                  USING ERRCODE = '23514';
          END IF;
          IF EXISTS (
              SELECT 1 FROM jsonb_array_elements(NEW.items_json) AS item(value)
              GROUP BY item.value ->> 'item_id'
              HAVING count(*) > 1
          ) THEN
              RAISE EXCEPTION 'Inspection checklist item identifiers must be unique'
                  USING ERRCODE = '23514';
          END IF;
          RETURN NEW;
      END;
      $$;
      CREATE TRIGGER trg_validate_refurbished_inspection_checklist_items
      BEFORE INSERT OR UPDATE OF items_json ON refurbished_inspection_checklist
      FOR EACH ROW
      EXECUTE FUNCTION validate_refurbished_inspection_checklist_items();
      """);
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION validate_refurbished_unit_inspection_snapshot()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    unit_status TEXT;
                    unit_shop_id BIGINT;
                    has_mandatory_failure BOOLEAN;
                    has_mandatory_incomplete BOOLEAN;
                    expected_functional_status TEXT;
                BEGIN
                    IF EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
                        WHERE length(btrim(COALESCE(result_item.value ->> 'item_id', ''))) = 0
                           OR COALESCE(result_item.value ->> 'result', '') NOT IN ('PASS', 'FAIL', 'NOT_TESTED')
                    ) THEN
                        RAISE EXCEPTION 'Inspection checklist results contain an invalid item or result'
                            USING ERRCODE = '23514';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
                        WHERE length(btrim(COALESCE(required_item.value ->> 'item_id', ''))) = 0
                           OR COALESCE(required_item.value ->> 'required', '') NOT IN ('true', 'false')
                    ) THEN
                        RAISE EXCEPTION 'Inspection required-item snapshot is invalid'
                            USING ERRCODE = '23514';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
                        GROUP BY result_item.value ->> 'item_id'
                        HAVING count(*) > 1
                    ) THEN
                        RAISE EXCEPTION 'Inspection checklist contains duplicate item identifiers'
                            USING ERRCODE = '23514';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
                        LEFT JOIN jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
                          ON result_item.value ->> 'item_id' = required_item.value ->> 'item_id'
                        WHERE result_item.value IS NULL
                           OR result_item.value ->> 'name' IS DISTINCT FROM required_item.value ->> 'name'
                           OR result_item.value ->> 'required' IS DISTINCT FROM required_item.value ->> 'required'
                           OR result_item.value ->> 'display_order' IS DISTINCT FROM required_item.value ->> 'display_order'
                    ) OR EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
                        LEFT JOIN jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
                          ON required_item.value ->> 'item_id' = result_item.value ->> 'item_id'
                        WHERE required_item.value IS NULL
                    ) THEN
                        RAISE EXCEPTION 'Inspection results must exactly match the immutable checklist item snapshot'
                            USING ERRCODE = '23514';
                    END IF;

                    SELECT status, current_shop_id
                    INTO unit_status, unit_shop_id
                    FROM refurbished_unit
                    WHERE id = NEW.refurbished_unit_id
                      AND company_id = NEW.company_id
                    FOR UPDATE;

                    IF NOT FOUND OR unit_status NOT IN ('AVAILABLE', 'QUARANTINED') OR unit_shop_id IS DISTINCT FROM NEW.shop_id THEN
                        RAISE EXCEPTION 'Inspection must match the current Shop of an AVAILABLE or QUARANTINED RefurbishedUnit'
                            USING ERRCODE = '23514';
                    END IF;

                    SELECT EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
                        JOIN jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
                          ON result_item.value ->> 'item_id' = required_item.value ->> 'item_id'
                        WHERE required_item.value ->> 'required' = 'true'
                          AND result_item.value ->> 'result' = 'FAIL'
                    )
                    INTO has_mandatory_failure;

                    SELECT EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
                        JOIN jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
                          ON result_item.value ->> 'item_id' = required_item.value ->> 'item_id'
                        WHERE required_item.value ->> 'required' = 'true'
                          AND result_item.value ->> 'result' = 'NOT_TESTED'
                    )
                    INTO has_mandatory_incomplete;

                    expected_functional_status := CASE
                        WHEN has_mandatory_failure THEN 'FAILED'
                        WHEN has_mandatory_incomplete THEN 'NOT_TESTED'
                        ELSE 'PASSED'
                    END;

                    IF NEW.functional_test_status <> expected_functional_status THEN
                        RAISE EXCEPTION 'Inspection functional status does not match its mandatory checklist results'
                            USING ERRCODE = '23514';
                    END IF;

                    IF expected_functional_status <> 'PASSED' THEN
                        UPDATE refurbished_unit
                        SET status = 'QUARANTINED',
                            updated_at = NEW.inspected_at,
                            version = version + 1
                        WHERE id = NEW.refurbished_unit_id
                          AND company_id = NEW.company_id
                          AND status = 'AVAILABLE';
                    END IF;

                    RETURN NEW;
                END;
                $$;

                DROP TRIGGER IF EXISTS trg_validate_refurbished_unit_inspection_snapshot ON refurbished_unit_inspection;

                CREATE TRIGGER trg_validate_refurbished_unit_inspection_snapshot
                BEFORE INSERT ON refurbished_unit_inspection
                FOR EACH ROW
                EXECUTE FUNCTION validate_refurbished_unit_inspection_snapshot();
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_validate_refurbished_unit_inspection_snapshot ON refurbished_unit_inspection;
                DROP FUNCTION IF EXISTS validate_refurbished_unit_inspection_snapshot();
                """);
            migrationBuilder.Sql("""
      DROP TRIGGER IF EXISTS trg_validate_refurbished_inspection_checklist_items ON refurbished_inspection_checklist;
      DROP FUNCTION IF EXISTS validate_refurbished_inspection_checklist_items();
      """);
            migrationBuilder.DropTable(
                name: "refurbished_inspection_checklist");

            migrationBuilder.DropTable(
                name: "refurbished_unit_accessory");

            migrationBuilder.DropTable(
                name: "refurbished_unit_acquisition_cost_history");

            migrationBuilder.DropTable(
                name: "refurbished_unit_asset_code_counter");

            migrationBuilder.DropTable(
                name: "refurbished_unit_attribute_value");

            migrationBuilder.DropTable(
                name: "refurbished_unit_event");

            migrationBuilder.DropTable(
                name: "refurbished_unit_image");

            migrationBuilder.DropTable(
                name: "refurbished_unit_inspection");

            migrationBuilder.DropTable(
                name: "refurbished_unit_sale_price_history");

            migrationBuilder.DropTable(
                name: "product_attribute_definition");

            migrationBuilder.DropTable(
                name: "stored_image");

            migrationBuilder.DropTable(
                name: "refurbished_unit");

            migrationBuilder.DropTable(
                name: "refurbished_condition_grade");
        }
    }
}
