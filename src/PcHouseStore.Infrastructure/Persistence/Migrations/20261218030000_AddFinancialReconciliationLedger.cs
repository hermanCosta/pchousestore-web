using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261218030000_AddFinancialReconciliationLedger")]
public sealed class AddFinancialReconciliationLedger : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "financial_reconciliation_run",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint").Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                business_date = table.Column<DateOnly>(type: "date", nullable: false),
                trigger = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                initiator_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                initiated_by_employee_id = table.Column<long>(type: "bigint", nullable: true),
                check_set_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                error_count = table.Column<int>(type: "integer", nullable: false),
                warning_count = table.Column<int>(type: "integer", nullable: false),
                info_count = table.Column<int>(type: "integer", nullable: false),
                scope_json = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_financial_reconciliation_run", x => x.id);
                table.UniqueConstraint("ak_financial_reconciliation_run_id_scope", x => new { x.id, x.company_id, x.shop_id });
                table.ForeignKey("fk_financial_reconciliation_run_shop_company", x => new { x.shop_id, x.company_id }, "shop", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.ForeignKey("fk_financial_reconciliation_run_employee_company", x => new { x.initiated_by_employee_id, x.company_id }, "employee", new[] { "id", "company_id" }, onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("ck_financial_reconciliation_run_trigger", "trigger IN ('MANUAL', 'SCHEDULED')");
                table.CheckConstraint("ck_financial_reconciliation_run_initiator", "(initiator_type = 'EMPLOYEE' AND initiated_by_employee_id IS NOT NULL) OR (initiator_type = 'SYSTEM' AND initiated_by_employee_id IS NULL)");
                table.CheckConstraint("ck_financial_reconciliation_run_status", "status IN ('RUNNING', 'PASSED', 'FAILED', 'INCOMPLETE')");
                table.CheckConstraint("ck_financial_reconciliation_run_completion", "(status = 'RUNNING' AND completed_at IS NULL) OR (status <> 'RUNNING' AND completed_at IS NOT NULL)");
                table.CheckConstraint("ck_financial_reconciliation_run_counts", "error_count >= 0 AND warning_count >= 0 AND info_count >= 0");
                table.CheckConstraint("ck_financial_reconciliation_run_scope", "jsonb_typeof(scope_json) = 'object'");
                table.CheckConstraint("ck_financial_reconciliation_run_check_version", "length(btrim(check_set_version)) > 0");
            });

        migrationBuilder.CreateTable(
            name: "financial_reconciliation_finding",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint").Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                run_id = table.Column<long>(type: "bigint", nullable: false),
                company_id = table.Column<long>(type: "bigint", nullable: false),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                check_code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                aggregate_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                aggregate_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                expected_amount = table.Column<decimal>(type: "numeric(19,2)", nullable: true),
                observed_amount = table.Column<decimal>(type: "numeric(19,2)", nullable: true),
                currency_code = table.Column<string>(type: "character(3)", nullable: false, defaultValue: "EUR"),
                message = table.Column<string>(type: "text", nullable: false),
                source_references_json = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_financial_reconciliation_finding", x => x.id);
                table.ForeignKey("fk_financial_reconciliation_finding_run_scope", x => new { x.run_id, x.company_id, x.shop_id }, "financial_reconciliation_run", new[] { "id", "company_id", "shop_id" }, onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("ck_financial_reconciliation_finding_severity", "severity IN ('ERROR', 'WARNING', 'INFO')");
                table.CheckConstraint("ck_financial_reconciliation_finding_currency", "currency_code = 'EUR'");
                table.CheckConstraint("ck_financial_reconciliation_finding_expected_amount", "expected_amount IS NULL OR abs(expected_amount) < 100000000000000000");
                table.CheckConstraint("ck_financial_reconciliation_finding_observed_amount", "observed_amount IS NULL OR abs(observed_amount) < 100000000000000000");
                table.CheckConstraint("ck_financial_reconciliation_finding_sources", "jsonb_typeof(source_references_json) = 'array'");
                table.CheckConstraint("ck_financial_reconciliation_finding_text", "length(btrim(check_code)) > 0 AND length(btrim(aggregate_type)) > 0 AND length(btrim(aggregate_id)) > 0 AND length(btrim(message)) > 0");
            });

        migrationBuilder.CreateIndex(
            name: "ix_financial_reconciliation_run_scope_started",
            table: "financial_reconciliation_run",
            columns: new[] { "company_id", "shop_id", "business_date", "started_at", "id" },
            descending: new[] { false, false, false, true, true });
        migrationBuilder.CreateIndex(
            name: "ix_financial_reconciliation_run_shop_id_company_id",
            table: "financial_reconciliation_run",
            columns: new[] { "shop_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_financial_reconciliation_run_initiated_by_employee_id_company_id",
            table: "financial_reconciliation_run",
            columns: new[] { "initiated_by_employee_id", "company_id" });

        migrationBuilder.CreateIndex(
            name: "ix_financial_reconciliation_run_shop_status_started",
            table: "financial_reconciliation_run",
            columns: new[] { "shop_id", "status", "started_at" });
        migrationBuilder.CreateIndex(
            name: "ix_financial_reconciliation_finding_run_severity",
            table: "financial_reconciliation_finding",
            columns: new[] { "run_id", "severity", "id" });
        migrationBuilder.CreateIndex(
            name: "ix_financial_reconciliation_finding_run_id_company_id_shop_id",
            table: "financial_reconciliation_finding",
            columns: new[] { "run_id", "company_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_financial_reconciliation_finding_aggregate",
            table: "financial_reconciliation_finding",
            columns: new[] { "company_id", "shop_id", "aggregate_type", "aggregate_id" });

        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION guard_financial_reconciliation_run()
            RETURNS trigger LANGUAGE plpgsql AS $reconciliation$
            BEGIN
                IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'financial_reconciliation_run_is_immutable' USING ERRCODE = '55000';
                END IF;

                IF OLD.status <> 'RUNNING'
                   OR NEW.status NOT IN ('PASSED', 'FAILED', 'INCOMPLETE')
                   OR ROW(NEW.id, NEW.company_id, NEW.shop_id, NEW.business_date, NEW.trigger,
                          NEW.initiator_type, NEW.initiated_by_employee_id, NEW.check_set_version,
                          NEW.started_at, NEW.scope_json)
                      IS DISTINCT FROM
                      ROW(OLD.id, OLD.company_id, OLD.shop_id, OLD.business_date, OLD.trigger,
                          OLD.initiator_type, OLD.initiated_by_employee_id, OLD.check_set_version,
                          OLD.started_at, OLD.scope_json)
                   OR NEW.completed_at IS NULL
                   OR NEW.error_count < 0 OR NEW.warning_count < 0 OR NEW.info_count < 0 THEN
                    RAISE EXCEPTION 'financial_reconciliation_run_transition_invalid' USING ERRCODE = '55000';
                END IF;

                RETURN NEW;
            END;
            $reconciliation$;

            CREATE TRIGGER trg_financial_reconciliation_run_guard
            BEFORE UPDATE OR DELETE ON financial_reconciliation_run
            FOR EACH ROW EXECUTE FUNCTION guard_financial_reconciliation_run();

            CREATE OR REPLACE FUNCTION guard_financial_reconciliation_finding()
            RETURNS trigger LANGUAGE plpgsql AS $reconciliation$
            BEGIN
                RAISE EXCEPTION 'financial_reconciliation_finding_is_immutable' USING ERRCODE = '55000';
            END;
            $reconciliation$;

            CREATE TRIGGER trg_financial_reconciliation_finding_guard
            BEFORE UPDATE OR DELETE ON financial_reconciliation_finding
            FOR EACH ROW EXECUTE FUNCTION guard_financial_reconciliation_finding();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS trg_financial_reconciliation_finding_guard ON financial_reconciliation_finding;
            DROP FUNCTION IF EXISTS guard_financial_reconciliation_finding();
            DROP TRIGGER IF EXISTS trg_financial_reconciliation_run_guard ON financial_reconciliation_run;
            DROP FUNCTION IF EXISTS guard_financial_reconciliation_run();
            """);
        migrationBuilder.DropTable(name: "financial_reconciliation_finding");
        migrationBuilder.DropTable(name: "financial_reconciliation_run");
    }
}
