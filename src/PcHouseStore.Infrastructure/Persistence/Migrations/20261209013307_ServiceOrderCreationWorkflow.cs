using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ServiceOrderCreationWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_item_subtype",
                table: "catalog_item");

            migrationBuilder.AddColumn<bool>(
                name: "requires_bad_sector_count",
                table: "catalog_item",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "idempotency_record",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    shop_id = table.Column<long>(type: "bigint", nullable: false),
                    operation_code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    resource_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    resource_id = table.Column<long>(type: "bigint", nullable: false),
                    idempotency_key = table.Column<Guid>(type: "uuid", nullable: false),
                    request_hash = table.Column<string>(type: "character(64)", nullable: false),
                    response_status = table.Column<int>(type: "integer", nullable: true),
                    response_body = table.Column<string>(type: "jsonb", nullable: true),
                    response_location = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_idempotency_record", x => x.id);
                    table.CheckConstraint("ck_idempotency_record_completion_shape", "(completed_at IS NULL AND expires_at IS NULL AND response_status IS NULL AND response_body IS NULL AND response_location IS NULL) OR (completed_at IS NOT NULL AND expires_at IS NOT NULL AND response_status IS NOT NULL AND response_body IS NOT NULL)");
                    table.CheckConstraint("ck_idempotency_record_request_hash", "request_hash ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "FK_idempotency_record_shop_shop_id",
                        column: x => x.shop_id,
                        principalTable: "shop",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_order_fault",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    service_order_id = table.Column<long>(type: "bigint", nullable: false),
                    fault_id = table.Column<long>(type: "bigint", nullable: false),
                    description_snapshot = table.Column<string>(type: "text", nullable: false),
                    removed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_order_fault", x => x.id);
                    table.ForeignKey(
                        name: "FK_service_order_fault_fault_fault_id",
                        column: x => x.fault_id,
                        principalTable: "fault",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_fault_service_order_service_order_id",
                        column: x => x.service_order_id,
                        principalTable: "service_order",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_item_subtype",
                table: "catalog_item",
                sql: "(kind = 'PRODUCT' AND product_category_id IS NOT NULL AND inventory_tracking_mode IN ('QUANTITY', 'SERIALIZED_UNIT') AND service_description IS NULL AND requires_bad_sector_count = FALSE) OR (kind = 'SERVICE' AND product_category_id IS NULL AND inventory_tracking_mode IS NULL AND service_description IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_idempotency_record_expires_at",
                table: "idempotency_record",
                column: "expires_at",
                filter: "expires_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "uq_idempotency_record_scope_key",
                table: "idempotency_record",
                columns: new[] { "shop_id", "operation_code", "resource_type", "resource_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_order_fault_fault_id",
                table: "service_order_fault",
                column: "fault_id");

            migrationBuilder.CreateIndex(
                name: "uq_service_order_fault_order_fault",
                table: "service_order_fault",
                columns: new[] { "service_order_id", "fault_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "idempotency_record");

            migrationBuilder.DropTable(
                name: "service_order_fault");

            migrationBuilder.DropCheckConstraint(
                name: "ck_catalog_item_subtype",
                table: "catalog_item");

            migrationBuilder.DropColumn(
                name: "requires_bad_sector_count",
                table: "catalog_item");

            migrationBuilder.AddCheckConstraint(
                name: "ck_catalog_item_subtype",
                table: "catalog_item",
                sql: "(kind = 'PRODUCT' AND product_category_id IS NOT NULL AND inventory_tracking_mode IN ('QUANTITY', 'SERIALIZED_UNIT') AND service_description IS NULL) OR (kind = 'SERVICE' AND product_category_id IS NULL AND inventory_tracking_mode IS NULL AND service_description IS NOT NULL)");
        }
    }
}
