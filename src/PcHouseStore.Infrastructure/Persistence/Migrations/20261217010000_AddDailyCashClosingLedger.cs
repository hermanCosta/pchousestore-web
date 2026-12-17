using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261217010000_AddDailyCashClosingLedger")]
public partial class AddDailyCashClosingLedger : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "daily_closing",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint")
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                business_date = table.Column<DateOnly>(type: "date", nullable: false),
                currency_code = table.Column<string>(type: "character(3)", nullable: false, defaultValue: "EUR"),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                opening_float = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                expected_cash = table.Column<decimal>(type: "numeric(19,2)", nullable: true),
                counted_cash = table.Column<decimal>(type: "numeric(19,2)", nullable: true),
                cash_variance = table.Column<decimal>(type: "numeric(19,2)", nullable: true),
                variance_reason = table.Column<string>(type: "text", nullable: true),
                opened_by_employee_id = table.Column<long>(type: "bigint", nullable: false),
                opened_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                closed_by_employee_id = table.Column<long>(type: "bigint", nullable: true),
                closed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_daily_closing", x => x.id);
                table.UniqueConstraint("ak_daily_closing_id_shop_company", x => new { x.id, x.shop_id, x.company_id });
                table.ForeignKey(
                    name: "fk_daily_closing_shop_company",
                    columns: x => new { x.shop_id, x.company_id },
                    principalTable: "shop",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_daily_closing_opened_by_employee",
                    columns: x => new { x.opened_by_employee_id, x.company_id },
                    principalTable: "employee",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_daily_closing_closed_by_employee",
                    columns: x => new { x.closed_by_employee_id, x.company_id },
                    principalTable: "employee",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.CheckConstraint(
                    "ck_daily_closing_status_snapshot",
                    "(status = 'OPEN' AND expected_cash IS NULL AND counted_cash IS NULL AND cash_variance IS NULL AND variance_reason IS NULL AND closed_by_employee_id IS NULL AND closed_at IS NULL) OR " +
                    "(status = 'CLOSED' AND expected_cash IS NOT NULL AND counted_cash IS NOT NULL AND cash_variance IS NOT NULL AND closed_by_employee_id IS NOT NULL AND closed_at IS NOT NULL AND cash_variance = counted_cash - expected_cash AND (cash_variance = 0 OR COALESCE(length(btrim(variance_reason)), 0) > 0))");
                table.CheckConstraint("ck_daily_closing_opening_float", "opening_float >= 0");
                table.CheckConstraint("ck_daily_closing_cash_values", "(expected_cash IS NULL OR expected_cash >= 0) AND (counted_cash IS NULL OR counted_cash >= 0)");
                table.CheckConstraint("ck_daily_closing_currency", "currency_code = 'EUR'");
                table.CheckConstraint("ck_daily_closing_status", "status IN ('OPEN', 'CLOSED')");
            });

        migrationBuilder.CreateTable(
            name: "daily_closing_cash_count",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint")
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                daily_closing_id = table.Column<long>(type: "bigint", nullable: false),
                denomination = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                subtotal = table.Column<decimal>(type: "numeric(19,2)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_daily_closing_cash_count", x => x.id);
                table.ForeignKey(
                    name: "fk_daily_closing_cash_count_closing_scope",
                    columns: x => new { x.daily_closing_id, x.shop_id, x.company_id },
                    principalTable: "daily_closing",
                    principalColumns: new[] { "id", "shop_id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("ck_daily_closing_cash_count_denomination", "denomination IN (500, 200, 100, 50, 20, 10, 5, 2, 1, 0.50, 0.20, 0.10, 0.05, 0.02, 0.01)");
                table.CheckConstraint("ck_daily_closing_cash_count_quantity", "quantity > 0");
                table.CheckConstraint("ck_daily_closing_cash_count_subtotal", "subtotal = denomination * quantity");
            });

        migrationBuilder.CreateTable(
            name: "cash_movement",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint")
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                daily_closing_id = table.Column<long>(type: "bigint", nullable: false),
                employee_id = table.Column<long>(type: "bigint", nullable: false),
                movement_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                amount = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                reason = table.Column<string>(type: "text", nullable: false),
                occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_cash_movement", x => x.id);
                table.ForeignKey(
                    name: "fk_cash_movement_closing_scope",
                    columns: x => new { x.daily_closing_id, x.shop_id, x.company_id },
                    principalTable: "daily_closing",
                    principalColumns: new[] { "id", "shop_id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_cash_movement_employee_company",
                    columns: x => new { x.employee_id, x.company_id },
                    principalTable: "employee",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("ck_cash_movement_type", "movement_type IN ('CASH_IN', 'CASH_OUT', 'SAFE_DROP')");
                table.CheckConstraint("ck_cash_movement_amount", "amount > 0");
                table.CheckConstraint("ck_cash_movement_reason", "length(btrim(reason)) > 0");
            });

        migrationBuilder.CreateTable(
            name: "daily_closing_correction",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint")
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                daily_closing_id = table.Column<long>(type: "bigint", nullable: false),
                employee_id = table.Column<long>(type: "bigint", nullable: false),
                signed_amount = table.Column<decimal>(type: "numeric(19,2)", nullable: false),
                reason = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_daily_closing_correction", x => x.id);
                table.ForeignKey(
                    name: "fk_daily_closing_correction_closing_scope",
                    columns: x => new { x.daily_closing_id, x.shop_id, x.company_id },
                    principalTable: "daily_closing",
                    principalColumns: new[] { "id", "shop_id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_daily_closing_correction_employee_company",
                    columns: x => new { x.employee_id, x.company_id },
                    principalTable: "employee",
                    principalColumns: new[] { "id", "company_id" },
                    onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("ck_daily_closing_correction_amount", "signed_amount <> 0");
                table.CheckConstraint("ck_daily_closing_correction_reason", "length(btrim(reason)) > 0");
            });

        migrationBuilder.CreateIndex(
            name: "uq_daily_closing_shop_business_date",
            table: "daily_closing",
            columns: new[] { "shop_id", "business_date" },
            unique: true);
        migrationBuilder.CreateIndex(
            name: "ix_daily_closing_company_business_date_status",
            table: "daily_closing",
            columns: new[] { "company_id", "business_date", "status" });
        migrationBuilder.CreateIndex(
            name: "uq_daily_closing_cash_count_denomination",
            table: "daily_closing_cash_count",
            columns: new[] { "daily_closing_id", "denomination" },
            unique: true);
        migrationBuilder.CreateIndex(
            name: "ix_cash_movement_closing_occurred",
            table: "cash_movement",
            columns: new[] { "daily_closing_id", "occurred_at", "id" });
        migrationBuilder.CreateIndex(
            name: "ix_daily_closing_correction_closing_created",
            table: "daily_closing_correction",
            columns: new[] { "daily_closing_id", "created_at", "id" });

        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION fn_daily_closing_immutable()
            RETURNS trigger AS $$
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'daily closing snapshots cannot be deleted';
                END IF;
                IF OLD.status <> 'OPEN' OR NEW.status <> 'CLOSED'
                   OR NEW.company_id IS DISTINCT FROM OLD.company_id
                   OR NEW.shop_id IS DISTINCT FROM OLD.shop_id
                   OR NEW.business_date IS DISTINCT FROM OLD.business_date
                   OR NEW.currency_code IS DISTINCT FROM OLD.currency_code
                   OR NEW.opening_float IS DISTINCT FROM OLD.opening_float
                   OR NEW.opened_by_employee_id IS DISTINCT FROM OLD.opened_by_employee_id
                   OR NEW.opened_at IS DISTINCT FROM OLD.opened_at THEN
                    RAISE EXCEPTION 'daily closing may transition only once from OPEN to CLOSED without changing opening identity';
                END IF;
                RETURN NEW;
            END;
            $$ LANGUAGE plpgsql;

            CREATE TRIGGER trg_daily_closing_immutable
            BEFORE UPDATE OR DELETE ON daily_closing
            FOR EACH ROW EXECUTE FUNCTION fn_daily_closing_immutable();

            CREATE OR REPLACE FUNCTION fn_cash_audit_append_only()
            RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'cash audit records are append-only';
            END;
            $$ LANGUAGE plpgsql;

            CREATE TRIGGER trg_daily_closing_cash_count_append_only
            BEFORE UPDATE OR DELETE ON daily_closing_cash_count
            FOR EACH ROW EXECUTE FUNCTION fn_cash_audit_append_only();
            CREATE TRIGGER trg_cash_movement_append_only
            BEFORE UPDATE OR DELETE ON cash_movement
            FOR EACH ROW EXECUTE FUNCTION fn_cash_audit_append_only();
            CREATE TRIGGER trg_daily_closing_correction_append_only
            BEFORE UPDATE OR DELETE ON daily_closing_correction
            FOR EACH ROW EXECUTE FUNCTION fn_cash_audit_append_only();

            CREATE OR REPLACE FUNCTION fn_cash_movement_requires_open_closing()
            RETURNS trigger AS $$
            DECLARE closing_status varchar(16);
            BEGIN
                SELECT status INTO closing_status
                FROM daily_closing
                WHERE id = NEW.daily_closing_id
                  AND shop_id = NEW.shop_id
                  AND company_id = NEW.company_id
                FOR UPDATE;
                IF closing_status IS DISTINCT FROM 'OPEN' THEN
                    RAISE EXCEPTION 'cash movements require the active OPEN daily closing';
                END IF;
                RETURN NEW;
            END;
            $$ LANGUAGE plpgsql;

            CREATE TRIGGER trg_cash_movement_requires_open_closing
            BEFORE INSERT ON cash_movement
            FOR EACH ROW EXECUTE FUNCTION fn_cash_movement_requires_open_closing();

            CREATE OR REPLACE FUNCTION fn_daily_closing_count_requires_open()
            RETURNS trigger AS $$
            DECLARE closing_status varchar(16);
            BEGIN
                SELECT status INTO closing_status
                FROM daily_closing
                WHERE id = NEW.daily_closing_id
                  AND shop_id = NEW.shop_id
                  AND company_id = NEW.company_id
                FOR UPDATE;
                IF closing_status IS DISTINCT FROM 'OPEN' THEN
                    RAISE EXCEPTION 'cash counts can only be added while the daily closing is OPEN';
                END IF;
                RETURN NEW;
            END;
            $$ LANGUAGE plpgsql;

            CREATE TRIGGER trg_daily_closing_count_requires_open
            BEFORE INSERT ON daily_closing_cash_count
            FOR EACH ROW EXECUTE FUNCTION fn_daily_closing_count_requires_open();

            CREATE OR REPLACE FUNCTION fn_daily_closing_correction_requires_closed()
            RETURNS trigger AS $$
            DECLARE closing_status varchar(16);
            BEGIN
                SELECT status INTO closing_status
                FROM daily_closing
                WHERE id = NEW.daily_closing_id
                  AND shop_id = NEW.shop_id
                  AND company_id = NEW.company_id
                FOR UPDATE;
                IF closing_status IS DISTINCT FROM 'CLOSED' THEN
                    RAISE EXCEPTION 'corrections can only reference a CLOSED daily closing';
                END IF;
                RETURN NEW;
            END;
            $$ LANGUAGE plpgsql;

            CREATE TRIGGER trg_daily_closing_correction_requires_closed
            BEFORE INSERT ON daily_closing_correction
            FOR EACH ROW EXECUTE FUNCTION fn_daily_closing_correction_requires_closed();

            CREATE OR REPLACE FUNCTION fn_daily_closing_count_total_matches()
            RETURNS trigger AS $$
            DECLARE count_rows integer;
            DECLARE count_total numeric(19,2);
            BEGIN
                IF NEW.status = 'CLOSED' THEN
                    SELECT COUNT(*), COALESCE(SUM(subtotal), 0)
                    INTO count_rows, count_total
                    FROM daily_closing_cash_count
                    WHERE daily_closing_id = NEW.id
                      AND shop_id = NEW.shop_id
                      AND company_id = NEW.company_id;
                    IF count_rows > 0 AND count_total <> NEW.counted_cash THEN
                        RAISE EXCEPTION 'denomination cash counts must equal counted_cash';
                    END IF;
                END IF;
                RETURN NEW;
            END;
            $$ LANGUAGE plpgsql;

            CREATE CONSTRAINT TRIGGER trg_daily_closing_count_total_matches
            AFTER UPDATE ON daily_closing
            DEFERRABLE INITIALLY DEFERRED
            FOR EACH ROW EXECUTE FUNCTION fn_daily_closing_count_total_matches();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS trg_daily_closing_count_total_matches ON daily_closing;
            DROP TRIGGER IF EXISTS trg_daily_closing_correction_requires_closed ON daily_closing_correction;
            DROP TRIGGER IF EXISTS trg_daily_closing_count_requires_open ON daily_closing_cash_count;
            DROP TRIGGER IF EXISTS trg_cash_movement_requires_open_closing ON cash_movement;
            DROP TRIGGER IF EXISTS trg_daily_closing_correction_append_only ON daily_closing_correction;
            DROP TRIGGER IF EXISTS trg_cash_movement_append_only ON cash_movement;
            DROP TRIGGER IF EXISTS trg_daily_closing_cash_count_append_only ON daily_closing_cash_count;
            DROP TRIGGER IF EXISTS trg_daily_closing_immutable ON daily_closing;
            DROP FUNCTION IF EXISTS fn_daily_closing_count_total_matches();
            DROP FUNCTION IF EXISTS fn_daily_closing_correction_requires_closed();
            DROP FUNCTION IF EXISTS fn_daily_closing_count_requires_open();
            DROP FUNCTION IF EXISTS fn_cash_movement_requires_open_closing();
            DROP FUNCTION IF EXISTS fn_cash_audit_append_only();
            DROP FUNCTION IF EXISTS fn_daily_closing_immutable();
            """);

        migrationBuilder.DropTable(name: "daily_closing_correction");
        migrationBuilder.DropTable(name: "cash_movement");
        migrationBuilder.DropTable(name: "daily_closing_cash_count");
        migrationBuilder.DropTable(name: "daily_closing");
    }
}
