using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddServiceOrderHistoryPersistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "ak_service_order_item_id_order",
                table: "service_order_item",
                columns: new[] { "id", "service_order_id" });

            migrationBuilder.CreateTable(
                name: "service_deposit",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    origin_shop_id = table.Column<long>(type: "bigint", nullable: false),
                    shop_id = table.Column<long>(type: "bigint", nullable: false),
                    service_order_id = table.Column<long>(type: "bigint", nullable: false),
                    purpose = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    currency_code = table.Column<string>(type: "character(3)", nullable: false, defaultValue: "EUR"),
                    target_amount = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "OPEN"),
                    review_required = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    terms_snapshot = table.Column<string>(type: "text", nullable: true),
                    notes = table.Column<string>(type: "text", nullable: true),
                    created_by_employee_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_deposit", x => x.id);
                    table.UniqueConstraint("ak_service_deposit_id_order", x => new { x.id, x.service_order_id });
                    table.UniqueConstraint("ak_service_deposit_id_order_company", x => new { x.id, x.service_order_id, x.company_id });
                    table.CheckConstraint("ck_service_deposit_purpose", "purpose IN ('PARTS_PREORDER', 'BOOKING_ADVANCE', 'SECURITY', 'OTHER')");
                    table.CheckConstraint("ck_service_deposit_status", "status IN ('OPEN', 'PARTIALLY_FUNDED', 'HELD', 'PARTIALLY_DISPOSED', 'CLOSED')");
                    table.CheckConstraint("ck_service_deposit_target_amount", "target_amount >= 0");
                    table.ForeignKey(
                        name: "FK_service_deposit_employee_created_by_employee_id_company_id",
                        columns: x => new { x.created_by_employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_deposit_service_order_service_order_id_company_id",
                        columns: x => new { x.service_order_id, x.company_id },
                        principalTable: "service_order",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_deposit_shop_origin_shop_id_company_id",
                        columns: x => new { x.origin_shop_id, x.company_id },
                        principalTable: "shop",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_deposit_shop_shop_id_company_id",
                        columns: x => new { x.shop_id, x.company_id },
                        principalTable: "shop",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_order_event",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    service_order_id = table.Column<long>(type: "bigint", nullable: false),
                    shop_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    event_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    from_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    to_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    description = table.Column<string>(type: "text", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: true),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_order_event", x => x.id);
                    table.UniqueConstraint("ak_service_order_event_id_order_company_shop", x => new { x.id, x.service_order_id, x.company_id, x.shop_id });
                    table.ForeignKey(
                        name: "FK_service_order_event_employee_employee_id_company_id",
                        columns: x => new { x.employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_event_service_order_service_order_id_company_~",
                        columns: x => new { x.service_order_id, x.company_id },
                        principalTable: "service_order",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_event_shop_shop_id_company_id",
                        columns: x => new { x.shop_id, x.company_id },
                        principalTable: "shop",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_order_transfer",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    service_order_id = table.Column<long>(type: "bigint", nullable: false),
                    source_shop_id = table.Column<long>(type: "bigint", nullable: false),
                    destination_shop_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "DRAFT"),
                    created_by_employee_id = table.Column<long>(type: "bigint", nullable: false),
                    dispatched_by_employee_id = table.Column<long>(type: "bigint", nullable: true),
                    received_by_employee_id = table.Column<long>(type: "bigint", nullable: true),
                    rejected_by_employee_id = table.Column<long>(type: "bigint", nullable: true),
                    return_dispatched_by_employee_id = table.Column<long>(type: "bigint", nullable: true),
                    returned_to_source_by_employee_id = table.Column<long>(type: "bigint", nullable: true),
                    cancelled_by_employee_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    dispatched_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    received_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    rejected_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    return_dispatched_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    returned_to_source_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancelled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    open_balance_transferred = table.Column<decimal>(type: "numeric(19,2)", nullable: false, defaultValue: 0m),
                    held_deposit_liability_transferred = table.Column<decimal>(type: "numeric(19,2)", nullable: false, defaultValue: 0m),
                    version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_order_transfer", x => x.id);
                    table.UniqueConstraint("ak_service_order_transfer_id_order_shops_company", x => new { x.id, x.service_order_id, x.source_shop_id, x.destination_shop_id, x.company_id });
                    table.CheckConstraint("ck_service_order_transfer_amounts_non_negative", "open_balance_transferred >= 0 AND held_deposit_liability_transferred >= 0");
                    table.CheckConstraint("ck_service_order_transfer_cancelled_actor_timestamp", "(cancelled_by_employee_id IS NULL) = (cancelled_at IS NULL)");
                    table.CheckConstraint("ck_service_order_transfer_dispatched_actor_timestamp", "(dispatched_by_employee_id IS NULL) = (dispatched_at IS NULL)");
                    table.CheckConstraint("ck_service_order_transfer_distinct_shops", "source_shop_id <> destination_shop_id");
                    table.CheckConstraint("ck_service_order_transfer_received_actor_timestamp", "(received_by_employee_id IS NULL) = (received_at IS NULL)");
                    table.CheckConstraint("ck_service_order_transfer_rejected_actor_timestamp", "(rejected_by_employee_id IS NULL) = (rejected_at IS NULL)");
                    table.CheckConstraint("ck_service_order_transfer_return_dispatched_actor_timestamp", "(return_dispatched_by_employee_id IS NULL) = (return_dispatched_at IS NULL)");
                    table.CheckConstraint("ck_service_order_transfer_returned_actor_timestamp", "(returned_to_source_by_employee_id IS NULL) = (returned_to_source_at IS NULL)");
                    table.CheckConstraint("ck_service_order_transfer_status", "status IN ('DRAFT', 'IN_TRANSIT', 'REJECTED', 'RETURN_IN_TRANSIT', 'RECEIVED', 'RETURNED_TO_SOURCE', 'CANCELLED')");
                    table.CheckConstraint("ck_service_order_transfer_version", "version > 0");
                    table.ForeignKey(
                        name: "FK_service_order_transfer_employee_cancelled_by_employee_id_co~",
                        columns: x => new { x.cancelled_by_employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_employee_created_by_employee_id_comp~",
                        columns: x => new { x.created_by_employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_employee_dispatched_by_employee_id_c~",
                        columns: x => new { x.dispatched_by_employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_employee_received_by_employee_id_com~",
                        columns: x => new { x.received_by_employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_employee_rejected_by_employee_id_com~",
                        columns: x => new { x.rejected_by_employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_employee_return_dispatched_by_employ~",
                        columns: x => new { x.return_dispatched_by_employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_employee_returned_to_source_by_emplo~",
                        columns: x => new { x.returned_to_source_by_employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_service_order_service_order_id_compa~",
                        columns: x => new { x.service_order_id, x.company_id },
                        principalTable: "service_order",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_shop_destination_shop_id_company_id",
                        columns: x => new { x.destination_shop_id, x.company_id },
                        principalTable: "shop",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_shop_source_shop_id_company_id",
                        columns: x => new { x.source_shop_id, x.company_id },
                        principalTable: "shop",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "deposit_application",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    shop_id = table.Column<long>(type: "bigint", nullable: false),
                    service_deposit_id = table.Column<long>(type: "bigint", nullable: false),
                    service_order_id = table.Column<long>(type: "bigint", nullable: false),
                    service_order_item_id = table.Column<long>(type: "bigint", nullable: true),
                    amount_applied = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    applied_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_deposit_application", x => x.id);
                    table.UniqueConstraint("ak_deposit_application_id_deposit_order_company", x => new { x.id, x.service_deposit_id, x.service_order_id, x.company_id });
                    table.UniqueConstraint("ak_deposit_application_id_deposit_order_company_shop", x => new { x.id, x.service_deposit_id, x.service_order_id, x.company_id, x.shop_id });
                    table.UniqueConstraint("ak_deposit_application_id_order", x => new { x.id, x.service_order_id });
                    table.UniqueConstraint("ak_deposit_application_id_order_company_shop", x => new { x.id, x.service_order_id, x.company_id, x.shop_id });
                    table.CheckConstraint("ck_deposit_application_amount_positive", "amount_applied > 0");
                    table.ForeignKey(
                        name: "FK_deposit_application_employee_employee_id_company_id",
                        columns: x => new { x.employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_deposit_application_service_deposit_service_deposit_id_serv~",
                        columns: x => new { x.service_deposit_id, x.service_order_id, x.company_id },
                        principalTable: "service_deposit",
                        principalColumns: new[] { "id", "service_order_id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_deposit_application_service_order_item_service_order_item_i~",
                        columns: x => new { x.service_order_item_id, x.service_order_id },
                        principalTable: "service_order_item",
                        principalColumns: new[] { "id", "service_order_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_deposit_application_service_order_service_order_id_company_~",
                        columns: x => new { x.service_order_id, x.company_id },
                        principalTable: "service_order",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_deposit_application_shop_shop_id_company_id",
                        columns: x => new { x.shop_id, x.company_id },
                        principalTable: "shop",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_order_transfer_financial_event",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    service_order_transfer_id = table.Column<long>(type: "bigint", nullable: false),
                    service_order_id = table.Column<long>(type: "bigint", nullable: false),
                    source_shop_id = table.Column<long>(type: "bigint", nullable: false),
                    destination_shop_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_name_snapshot = table.Column<string>(type: "text", nullable: false),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    currency_code = table.Column<string>(type: "character(3)", nullable: false, defaultValue: "EUR"),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_order_transfer_financial_event", x => x.id);
                    table.UniqueConstraint("ak_transfer_financial_event_id_order_company_currency", x => new { x.id, x.service_order_id, x.company_id, x.currency_code });
                    table.UniqueConstraint("ak_transfer_financial_event_id_transfer_order_company", x => new { x.id, x.service_order_transfer_id, x.service_order_id, x.company_id });
                    table.ForeignKey(
                        name: "FK_service_order_transfer_financial_event_employee_employee_id~",
                        columns: x => new { x.employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_financial_event_service_order_transf~",
                        columns: x => new { x.service_order_transfer_id, x.service_order_id, x.source_shop_id, x.destination_shop_id, x.company_id },
                        principalTable: "service_order_transfer",
                        principalColumns: new[] { "id", "service_order_id", "source_shop_id", "destination_shop_id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_order_transfer_event",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    service_order_transfer_id = table.Column<long>(type: "bigint", nullable: false),
                    service_order_id = table.Column<long>(type: "bigint", nullable: false),
                    source_shop_id = table.Column<long>(type: "bigint", nullable: false),
                    destination_shop_id = table.Column<long>(type: "bigint", nullable: false),
                    actor_shop_id = table.Column<long>(type: "bigint", nullable: false),
                    event_type = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    from_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    to_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_name_snapshot = table.Column<string>(type: "text", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: true),
                    device_condition = table.Column<string>(type: "text", nullable: true),
                    observations = table.Column<string>(type: "text", nullable: true),
                    financial_event_id = table.Column<long>(type: "bigint", nullable: true),
                    outcome_reference = table.Column<string>(type: "text", nullable: true),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_order_transfer_event", x => x.id);
                    table.UniqueConstraint("ak_transfer_event_id_order_company_actor_shop", x => new { x.id, x.service_order_id, x.company_id, x.actor_shop_id });
                    table.CheckConstraint("ck_transfer_event_actor_shop", "actor_shop_id IN (source_shop_id, destination_shop_id)");
                    table.CheckConstraint("ck_transfer_event_financial_reference_shape", "(event_type = 'TRANSFER_RECEIVED' AND financial_event_id IS NOT NULL) OR (event_type <> 'TRANSFER_RECEIVED' AND financial_event_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_service_order_transfer_event_employee_employee_id_company_id",
                        columns: x => new { x.employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_event_service_order_transfer_financi~",
                        columns: x => new { x.financial_event_id, x.service_order_transfer_id, x.service_order_id, x.company_id },
                        principalTable: "service_order_transfer_financial_event",
                        principalColumns: new[] { "id", "service_order_transfer_id", "service_order_id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_event_service_order_transfer_service~",
                        columns: x => new { x.service_order_transfer_id, x.service_order_id, x.source_shop_id, x.destination_shop_id, x.company_id },
                        principalTable: "service_order_transfer",
                        principalColumns: new[] { "id", "service_order_id", "source_shop_id", "destination_shop_id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_transfer_event_shop_actor_shop_id_company_id",
                        columns: x => new { x.actor_shop_id, x.company_id },
                        principalTable: "shop",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_order_history",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    service_order_id = table.Column<long>(type: "bigint", nullable: false),
                    shop_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_name_snapshot = table.Column<string>(type: "text", nullable: false),
                    entry_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    metadata_json = table.Column<string>(type: "jsonb", nullable: true),
                    service_order_event_id = table.Column<long>(type: "bigint", nullable: true),
                    payment_transaction_id = table.Column<long>(type: "bigint", nullable: true),
                    deposit_application_id = table.Column<long>(type: "bigint", nullable: true),
                    service_order_transfer_event_id = table.Column<long>(type: "bigint", nullable: true),
                    corrects_history_entry_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_order_history", x => x.id);
                    table.UniqueConstraint("ak_service_order_history_id_order_company", x => new { x.id, x.service_order_id, x.company_id });
                    table.CheckConstraint("ck_service_order_history_not_self_correction", "corrects_history_entry_id IS DISTINCT FROM id");
                    table.CheckConstraint("ck_service_order_history_single_source", "num_nonnulls(service_order_event_id, payment_transaction_id, deposit_application_id, service_order_transfer_event_id) <= 1");
                    table.ForeignKey(
                        name: "FK_service_order_history_deposit_application_deposit_applicati~",
                        columns: x => new { x.deposit_application_id, x.service_order_id, x.company_id, x.shop_id },
                        principalTable: "deposit_application",
                        principalColumns: new[] { "id", "service_order_id", "company_id", "shop_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_history_employee_employee_id_company_id",
                        columns: x => new { x.employee_id, x.company_id },
                        principalTable: "employee",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_history_service_order_event_service_order_eve~",
                        columns: x => new { x.service_order_event_id, x.service_order_id, x.company_id, x.shop_id },
                        principalTable: "service_order_event",
                        principalColumns: new[] { "id", "service_order_id", "company_id", "shop_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_history_service_order_history_corrects_histor~",
                        columns: x => new { x.corrects_history_entry_id, x.service_order_id, x.company_id },
                        principalTable: "service_order_history",
                        principalColumns: new[] { "id", "service_order_id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_history_service_order_service_order_id_compan~",
                        columns: x => new { x.service_order_id, x.company_id },
                        principalTable: "service_order",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_history_service_order_transfer_event_service_~",
                        columns: x => new { x.service_order_transfer_event_id, x.service_order_id, x.company_id, x.shop_id },
                        principalTable: "service_order_transfer_event",
                        principalColumns: new[] { "id", "service_order_id", "company_id", "actor_shop_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_service_order_history_shop_shop_id_company_id",
                        columns: x => new { x.shop_id, x.company_id },
                        principalTable: "shop",
                        principalColumns: new[] { "id", "company_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_deposit_application_deposit_order_company",
                table: "deposit_application",
                columns: new[] { "service_deposit_id", "service_order_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_deposit_application_employee_company",
                table: "deposit_application",
                columns: new[] { "employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_deposit_application_item_order",
                table: "deposit_application",
                columns: new[] { "service_order_item_id", "service_order_id" },
                filter: "service_order_item_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_deposit_application_order_company",
                table: "deposit_application",
                columns: new[] { "service_order_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_deposit_application_shop_company",
                table: "deposit_application",
                columns: new[] { "shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_deposit_created_by_employee_id_company_id",
                table: "service_deposit",
                columns: new[] { "created_by_employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_deposit_origin_shop_id_company_id",
                table: "service_deposit",
                columns: new[] { "origin_shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_deposit_service_order_id_company_id",
                table: "service_deposit",
                columns: new[] { "service_order_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_deposit_shop_id_company_id",
                table: "service_deposit",
                columns: new[] { "shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_service_order_event_employee_company",
                table: "service_order_event",
                columns: new[] { "employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_service_order_event_order_company",
                table: "service_order_event",
                columns: new[] { "service_order_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_service_order_event_shop_company",
                table: "service_order_event",
                columns: new[] { "shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_service_order_history_correction_chronology",
                table: "service_order_history",
                columns: new[] { "corrects_history_entry_id", "created_at", "id" },
                filter: "corrects_history_entry_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_service_order_history_correction_fk",
                table: "service_order_history",
                columns: new[] { "corrects_history_entry_id", "service_order_id", "company_id" },
                filter: "corrects_history_entry_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_service_order_history_employee_company",
                table: "service_order_history",
                columns: new[] { "employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_service_order_history_order_company",
                table: "service_order_history",
                columns: new[] { "service_order_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_service_order_history_shop_company",
                table: "service_order_history",
                columns: new[] { "shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_service_order_history_top_level_chronology",
                table: "service_order_history",
                columns: new[] { "service_order_id", "created_at", "id" },
                filter: "corrects_history_entry_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "uq_service_order_history_deposit_application_source",
                table: "service_order_history",
                columns: new[] { "deposit_application_id", "service_order_id", "company_id", "shop_id" },
                unique: true,
                filter: "deposit_application_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "uq_service_order_history_event_source",
                table: "service_order_history",
                columns: new[] { "service_order_event_id", "service_order_id", "company_id", "shop_id" },
                unique: true,
                filter: "service_order_event_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "uq_service_order_history_transfer_event_source",
                table: "service_order_history",
                columns: new[] { "service_order_transfer_event_id", "service_order_id", "company_id", "shop_id" },
                unique: true,
                filter: "service_order_transfer_event_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_service_order_transfer_cancelled_by_employee_id_company_id",
                table: "service_order_transfer",
                columns: new[] { "cancelled_by_employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_order_transfer_created_by_employee_id_company_id",
                table: "service_order_transfer",
                columns: new[] { "created_by_employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_order_transfer_destination_shop_id_company_id",
                table: "service_order_transfer",
                columns: new[] { "destination_shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_order_transfer_dispatched_by_employee_id_company_id",
                table: "service_order_transfer",
                columns: new[] { "dispatched_by_employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_order_transfer_received_by_employee_id_company_id",
                table: "service_order_transfer",
                columns: new[] { "received_by_employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_order_transfer_rejected_by_employee_id_company_id",
                table: "service_order_transfer",
                columns: new[] { "rejected_by_employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_order_transfer_return_dispatched_by_employee_id_com~",
                table: "service_order_transfer",
                columns: new[] { "return_dispatched_by_employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_order_transfer_returned_to_source_by_employee_id_co~",
                table: "service_order_transfer",
                columns: new[] { "returned_to_source_by_employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_order_transfer_service_order_id_company_id",
                table: "service_order_transfer",
                columns: new[] { "service_order_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_service_order_transfer_source_shop_id_company_id",
                table: "service_order_transfer",
                columns: new[] { "source_shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_event_actor_shop_company",
                table: "service_order_transfer_event",
                columns: new[] { "actor_shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_event_employee_company",
                table: "service_order_transfer_event",
                columns: new[] { "employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_event_financial_fk",
                table: "service_order_transfer_event",
                columns: new[] { "financial_event_id", "service_order_transfer_id", "service_order_id", "company_id" },
                filter: "financial_event_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_transfer_event_order_type",
                table: "service_order_transfer_event",
                columns: new[] { "service_order_id", "event_type" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_event_transfer_scope",
                table: "service_order_transfer_event",
                columns: new[] { "service_order_transfer_id", "service_order_id", "source_shop_id", "destination_shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "uq_transfer_event_received_per_transfer",
                table: "service_order_transfer_event",
                column: "service_order_transfer_id",
                unique: true,
                filter: "event_type = 'TRANSFER_RECEIVED'");

            migrationBuilder.CreateIndex(
                name: "ix_transfer_financial_event_employee_company",
                table: "service_order_transfer_financial_event",
                columns: new[] { "employee_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transfer_financial_event_transfer_scope",
                table: "service_order_transfer_financial_event",
                columns: new[] { "service_order_transfer_id", "service_order_id", "source_shop_id", "destination_shop_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "uq_transfer_financial_event_transfer",
                table: "service_order_transfer_financial_event",
                column: "service_order_transfer_id",
                unique: true);

            migrationBuilder.Sql("""
                CREATE FUNCTION prevent_append_only_mutation()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $function$
                BEGIN
                    RAISE EXCEPTION
                        'Table %.% is append-only; operation % is not allowed.',
                        TG_TABLE_SCHEMA,
                        TG_TABLE_NAME,
                        TG_OP
                    USING ERRCODE = '55000';

                    RETURN NULL;
                END;
                $function$;

                CREATE TRIGGER trg_service_order_history_no_update_delete
                BEFORE UPDATE OR DELETE ON service_order_history
                FOR EACH STATEMENT
                EXECUTE FUNCTION prevent_append_only_mutation();

                CREATE TRIGGER trg_service_order_history_no_truncate
                BEFORE TRUNCATE ON service_order_history
                FOR EACH STATEMENT
                EXECUTE FUNCTION prevent_append_only_mutation();

                CREATE TRIGGER trg_service_order_event_no_update_delete
                BEFORE UPDATE OR DELETE ON service_order_event
                FOR EACH STATEMENT
                EXECUTE FUNCTION prevent_append_only_mutation();

                CREATE TRIGGER trg_service_order_event_no_truncate
                BEFORE TRUNCATE ON service_order_event
                FOR EACH STATEMENT
                EXECUTE FUNCTION prevent_append_only_mutation();

                CREATE TRIGGER trg_deposit_application_no_update_delete
                BEFORE UPDATE OR DELETE ON deposit_application
                FOR EACH STATEMENT
                EXECUTE FUNCTION prevent_append_only_mutation();

                CREATE TRIGGER trg_deposit_application_no_truncate
                BEFORE TRUNCATE ON deposit_application
                FOR EACH STATEMENT
                EXECUTE FUNCTION prevent_append_only_mutation();

                CREATE TRIGGER trg_service_order_transfer_event_no_update_delete
                BEFORE UPDATE OR DELETE ON service_order_transfer_event
                FOR EACH STATEMENT
                EXECUTE FUNCTION prevent_append_only_mutation();

                CREATE TRIGGER trg_service_order_transfer_event_no_truncate
                BEFORE TRUNCATE ON service_order_transfer_event
                FOR EACH STATEMENT
                EXECUTE FUNCTION prevent_append_only_mutation();

                CREATE TRIGGER trg_service_order_transfer_financial_event_no_update_delete
                BEFORE UPDATE OR DELETE ON service_order_transfer_financial_event
                FOR EACH STATEMENT
                EXECUTE FUNCTION prevent_append_only_mutation();

                CREATE TRIGGER trg_service_order_transfer_financial_event_no_truncate
                BEFORE TRUNCATE ON service_order_transfer_financial_event
                FOR EACH STATEMENT
                EXECUTE FUNCTION prevent_append_only_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_service_order_history_no_update_delete
                    ON service_order_history;
                DROP TRIGGER IF EXISTS trg_service_order_history_no_truncate
                    ON service_order_history;

                DROP TRIGGER IF EXISTS trg_service_order_event_no_update_delete
                    ON service_order_event;
                DROP TRIGGER IF EXISTS trg_service_order_event_no_truncate
                    ON service_order_event;

                DROP TRIGGER IF EXISTS trg_deposit_application_no_update_delete
                    ON deposit_application;
                DROP TRIGGER IF EXISTS trg_deposit_application_no_truncate
                    ON deposit_application;

                DROP TRIGGER IF EXISTS trg_service_order_transfer_event_no_update_delete
                    ON service_order_transfer_event;
                DROP TRIGGER IF EXISTS trg_service_order_transfer_event_no_truncate
                    ON service_order_transfer_event;

                DROP TRIGGER IF EXISTS trg_service_order_transfer_financial_event_no_update_delete
                    ON service_order_transfer_financial_event;
                DROP TRIGGER IF EXISTS trg_service_order_transfer_financial_event_no_truncate
                    ON service_order_transfer_financial_event;

                DROP FUNCTION IF EXISTS prevent_append_only_mutation();
                """);

            migrationBuilder.DropTable(
                name: "service_order_history");

            migrationBuilder.DropTable(
                name: "deposit_application");

            migrationBuilder.DropTable(
                name: "service_order_event");

            migrationBuilder.DropTable(
                name: "service_order_transfer_event");

            migrationBuilder.DropTable(
                name: "service_deposit");

            migrationBuilder.DropTable(
                name: "service_order_transfer_financial_event");

            migrationBuilder.DropTable(
                name: "service_order_transfer");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_service_order_item_id_order",
                table: "service_order_item");
        }
    }
}
