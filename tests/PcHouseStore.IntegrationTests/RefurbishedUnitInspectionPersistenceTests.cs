using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Refurbished.Inspections;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class RefurbishedUnitInspectionPersistenceTests
{
    [PostgreSqlFact]
    public async Task SubmitAsync_FailedInspectionQuarantinesUnitAndPassingReinspectionPreservesBothSnapshots()
    {
        var fixture = await CreateFixtureAsync();
        try
        {
            RefurbishedUnitInspectionSubmittedDto failed;
            await using (var context = CreateContext(fixture.ConnectionString))
            {
                var repository = CreateRepository(context, fixture);
                failed = await repository.SubmitAsync(
                    Command(
                        fixture.UnitId,
                        new("power", "FAIL", "Device does not power on"),
                        new("screen", "PASS")),
                    Actor(fixture.EmployeeId));
            }

            Assert.Equal("FAILED", failed.FunctionalTestStatus);
            Assert.Equal("QUARANTINED", failed.UnitStatus);

            await using (var context = CreateContext(fixture.ConnectionString))
            {
                var checklist = await context.RefurbishedInspectionChecklists.SingleAsync();
                checklist.Version = "v2";
                checklist.ItemsJson = """
                    [
                      { "item_id": "power", "name": "Power on", "required": true, "display_order": 1 },
                      { "item_id": "screen", "name": "Screen", "required": true, "display_order": 2 },
                      { "item_id": "battery", "name": "Battery health", "required": true, "display_order": 3 }
                    ]
                    """;
                checklist.UpdatedAt = DateTime.UtcNow;
                await context.SaveChangesAsync();
            }

            RefurbishedUnitInspectionSubmittedDto passed;
            await using (var context = CreateContext(fixture.ConnectionString))
            {
                var repository = CreateRepository(context, fixture);
                passed = await repository.SubmitAsync(
                    Command(
                        fixture.UnitId,
                        new("power", "PASS"),
                        new("screen", "PASS"),
                        new("battery", "PASS")) with
                    {
                        KnownCosmeticDefects = null,
                        Notes = "Re-inspection completed."
                    },
                    Actor(fixture.EmployeeId));
            }

            Assert.Equal("PASSED", passed.FunctionalTestStatus);
            Assert.Equal("QUARANTINED", passed.UnitStatus);
            Assert.Equal("v2", passed.ChecklistVersion);

            await using var verification = new NpgsqlConnection(fixture.ConnectionString);
            await verification.OpenAsync();
            await using var command = verification.CreateCommand();
            command.CommandText = """
                SELECT
                    i.id,
                    i.checklist_version,
                    i.functional_test_status,
                    i.required_item_configuration_snapshot_json::text,
                    i.checklist_results_json::text,
                    i.known_cosmetic_defects,
                    i.missing_accessories_json::text,
                    u.status,
                    u.functional_test_status,
                    u.known_cosmetic_defects
                FROM refurbished_unit_inspection i
                JOIN refurbished_unit u
                  ON u.id = i.refurbished_unit_id
                 AND u.company_id = i.company_id
                ORDER BY i.id
                """;

            var snapshots = new List<InspectionSnapshot>();
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    snapshots.Add(new InspectionSnapshot(
                        reader.GetInt64(0),
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.GetString(3),
                        reader.GetString(4),
                        reader.GetString(5),
                        reader.GetString(6),
                        reader.GetString(7),
                        reader.GetString(8),
                        reader.GetString(9)));
                }
            }

            Assert.Equal(2, snapshots.Count);
            var first = snapshots[0];
            var second = snapshots[1];

            Assert.Equal("v1", first.ChecklistVersion);
            Assert.Equal("FAILED", first.FunctionalTestStatus);
            using var firstRequiredSnapshot = JsonDocument.Parse(first.RequiredSnapshot);
            Assert.Equal("Power on", firstRequiredSnapshot.RootElement[0].GetProperty("name").GetString());
            using var firstResultsSnapshot = JsonDocument.Parse(first.ResultsSnapshot);
            Assert.Equal("FAIL", firstResultsSnapshot.RootElement[0].GetProperty("result").GetString());
            Assert.Contains("Missing charger", first.MissingAccessoriesSnapshot, StringComparison.Ordinal);

            Assert.Equal("v2", second.ChecklistVersion);
            Assert.Equal("PASSED", second.FunctionalTestStatus);
            using var secondRequiredSnapshot = JsonDocument.Parse(second.RequiredSnapshot);
            Assert.Contains(
                secondRequiredSnapshot.RootElement.EnumerateArray(),
                item => item.GetProperty("item_id").GetString() == "battery");
            using var secondResultsSnapshot = JsonDocument.Parse(second.ResultsSnapshot);
            Assert.All(
                secondResultsSnapshot.RootElement.EnumerateArray(),
                item => Assert.Equal("PASS", item.GetProperty("result").GetString()));
            Assert.Equal("Missing charger", second.KnownCosmeticDefects);
            Assert.Contains("Missing charger", second.MissingAccessoriesSnapshot, StringComparison.Ordinal);

            Assert.Equal("QUARANTINED", second.UnitStatus);
            Assert.Equal("PASSED", second.UnitFunctionalStatus);
            Assert.Equal("Missing charger", second.UnitKnownCosmeticDefects);

            await AssertInspectionEvidenceMutationRejectedAsync(
                fixture.ConnectionString,
                $"UPDATE refurbished_unit_inspection SET notes = 'tampered' WHERE id = {first.Id}");
            await AssertInspectionEvidenceMutationRejectedAsync(
                fixture.ConnectionString,
                $"DELETE FROM refurbished_unit_inspection WHERE id = {first.Id}");

            await using var countCommand = verification.CreateCommand();
            countCommand.CommandText = "SELECT count(*) FROM refurbished_unit_inspection";
            Assert.Equal(2L, (long)(await countCommand.ExecuteScalarAsync())!);
        }
        finally
        {
            await DropFixtureAsync(fixture);
        }
    }

    [PostgreSqlFact]
    public async Task PostgreSql_RejectsInspectionSnapshotsThatOmitOrMisclassifyChecklistItems()
    {
        var fixture = await CreateFixtureAsync();
        try
        {
            const string requiredSnapshot = """
                [
                  { "item_id": "power", "name": "Power on", "required": true, "display_order": 1 },
                  { "item_id": "screen", "name": "Screen", "required": false, "display_order": 2 }
                ]
                """;

            const string incompleteResults = """
                [
                  { "item_id": "power", "name": "Power on", "required": true, "display_order": 1, "result": "PASS" }
                ]
                """;

            await AssertSnapshotRejectedAsync(
                fixture.ConnectionString,
                requiredSnapshot,
                incompleteResults,
                "PASSED");

            const string mismatchedResults = """
                [
                  { "item_id": "power", "name": "Power on", "required": true, "display_order": 1, "result": "FAIL" },
                  { "item_id": "screen", "name": "Screen", "required": false, "display_order": 2, "result": "PASS" }
                ]
                """;

            await AssertSnapshotRejectedAsync(
                fixture.ConnectionString,
                requiredSnapshot,
                mismatchedResults,
                "PASSED");

            await using var verification = new NpgsqlConnection(fixture.ConnectionString);
            await verification.OpenAsync();
            await using var command = verification.CreateCommand();
            command.CommandText = "SELECT count(*) FROM refurbished_unit_inspection";
            Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
        }
        finally
        {
            await DropFixtureAsync(fixture);
        }
    }

    [PostgreSqlFact]
    public async Task SubmitAsync_RejectsMissingOrInactiveChecklistWithoutCreatingInspection()
    {
        var fixture = await CreateFixtureAsync();
        try
        {
            await using (var context = CreateContext(fixture.ConnectionString))
            {
                var checklist = await context.RefurbishedInspectionChecklists.SingleAsync();
                checklist.IsActive = false;
                checklist.UpdatedAt = DateTime.UtcNow;
                await context.SaveChangesAsync();
            }

            await using (var context = CreateContext(fixture.ConnectionString))
            {
                var repository = CreateRepository(context, fixture);
                var exception = await Assert.ThrowsAsync<RefurbishedUnitInspectionException>(() =>
                    repository.SubmitAsync(
                        Command(fixture.UnitId, new RefurbishedInspectionItemResult("power", "PASS")),
                        Actor(fixture.EmployeeId)));

                Assert.Equal("active_checklist_not_found", exception.Code);
                Assert.Equal(409, exception.StatusCode);
            }

            await using var verification = new NpgsqlConnection(fixture.ConnectionString);
            await verification.OpenAsync();
            await using var command = verification.CreateCommand();
            command.CommandText = """
                SELECT
                    (SELECT count(*) FROM refurbished_unit_inspection),
                    (SELECT status FROM refurbished_unit WHERE id = @unit_id)
                """;
            command.Parameters.AddWithValue("unit_id", fixture.UnitId);
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(0L, reader.GetInt64(0));
            Assert.Equal("AVAILABLE", reader.GetString(1));
        }
        finally
        {
            await DropFixtureAsync(fixture);
        }
    }

    private static SubmitRefurbishedUnitInspectionCommand Command(
        long unitId,
        params RefurbishedInspectionItemResult[] results) =>
        new(
            unitId,
            1,
            null,
            "Inspection submitted.",
            results,
            new EmployeeCredentialChallenge("EMP001", "unused-in-repository-test"));

    private static ValidatedEmployee Actor(long employeeId) =>
        new(employeeId, "Integration Test Employee", "EMPLOYEE");

    private static RefurbishedUnitInspectionRepository CreateRepository(
        PcHouseStoreDbContext context,
        Fixture fixture) =>
        new(context, new TestShopSession(fixture.CompanyId, fixture.ShopId), TimeProvider.System);

    private static PcHouseStoreDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new PcHouseStoreDbContext(options);
    }

    private static async Task<Fixture> CreateFixtureAsync()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING");
        Assert.False(string.IsNullOrWhiteSpace(baseConnectionString));

        var schema = $"pc_house_store_refurbished_inspection_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            SearchPath = schema
        }.ConnectionString;

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var createTables = connection.CreateCommand();
            createTables.CommandText = """
                CREATE TABLE shop (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    is_active boolean NOT NULL
                );
                CREATE TABLE product_category (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    name varchar(160) NOT NULL,
                    code varchar(40) NOT NULL,
                    description text NULL,
                    is_active boolean NOT NULL,
                    created_at timestamptz NOT NULL,
                    updated_at timestamptz NOT NULL
                );
                CREATE TABLE catalog_item (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    kind varchar(20) NOT NULL,
                    name varchar(200) NOT NULL,
                    sku varchar(12) NULL,
                    list_price numeric(19,2) NOT NULL,
                    product_category_id bigint NULL,
                    inventory_tracking_mode varchar(24) NULL,
                    is_quantity_tracked_product boolean NOT NULL DEFAULT false,
                    is_serialized_unit_product boolean NOT NULL DEFAULT false,
                    service_description text NULL,
                    requires_bad_sector_count boolean NOT NULL DEFAULT false,
                    is_active boolean NOT NULL,
                    created_at timestamptz NOT NULL,
                    updated_at timestamptz NOT NULL
                );
                CREATE TABLE employee (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    employee_code varchar(40) NOT NULL,
                    password_hash varchar(512) NOT NULL,
                    is_active boolean NOT NULL,
                    must_change_password_at_next_use boolean NOT NULL DEFAULT false,
                    credential_version bigint NOT NULL DEFAULT 1,
                    created_at timestamptz NOT NULL,
                    updated_at timestamptz NOT NULL
                );
                CREATE TABLE refurbished_condition_grade (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    code varchar(1) NOT NULL,
                    name varchar(80) NOT NULL,
                    is_active boolean NOT NULL
                );
                CREATE TABLE refurbished_unit (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    product_catalog_item_id bigint NOT NULL,
                    is_serialized_unit_product boolean NOT NULL DEFAULT true,
                    current_shop_id bigint NULL,
                    asset_code varchar(32) NOT NULL,
                    manufacturer_name_normalized varchar(160) NULL,
                    serial_number_normalized varchar(160) NULL,
                    brand varchar(160) NOT NULL,
                    model varchar(160) NOT NULL,
                    acquisition_source varchar(200) NULL,
                    acquisition_reference text NULL,
                    acquisition_notes text NULL,
                    condition_grade_id bigint NOT NULL,
                    functional_test_status varchar(24) NOT NULL,
                    status varchar(24) NOT NULL,
                    description text NULL,
                    known_cosmetic_defects text NULL,
                    acquisition_date date NOT NULL,
                    acquisition_cost numeric(19,2) NOT NULL,
                    sale_price numeric(19,2) NOT NULL,
                    created_at timestamptz NOT NULL,
                    updated_at timestamptz NOT NULL,
                    version bigint NOT NULL
                );
                CREATE TABLE refurbished_inspection_checklist (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    product_category_id bigint NOT NULL,
                    version varchar(80) NOT NULL,
                    items_json jsonb NOT NULL,
                    is_active boolean NOT NULL,
                    created_at timestamptz NOT NULL,
                    updated_at timestamptz NOT NULL
                );
                CREATE TABLE refurbished_unit_accessory (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    refurbished_unit_id bigint NOT NULL,
                    name varchar(160) NOT NULL,
                    status varchar(16) NOT NULL,
                    notes text NULL,
                    display_order integer NOT NULL,
                    created_at timestamptz NOT NULL,
                    updated_at timestamptz NOT NULL
                );
                CREATE TABLE refurbished_unit_inspection (
                    id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    company_id bigint NOT NULL,
                    refurbished_unit_id bigint NOT NULL,
                    shop_id bigint NOT NULL,
                    employee_id bigint NOT NULL,
                    condition_grade_id bigint NOT NULL,
                    functional_test_status varchar(24) NOT NULL,
                    checklist_version varchar(80) NOT NULL,
                    required_item_configuration_snapshot_json jsonb NOT NULL,
                    checklist_results_json jsonb NOT NULL,
                    known_cosmetic_defects text NOT NULL,
                    missing_accessories_json jsonb NOT NULL,
                    inspected_at timestamptz NOT NULL,
                    notes text NULL
                );

                CREATE OR REPLACE FUNCTION validate_refurbished_unit_inspection_snapshot()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    unit_status text;
                    unit_shop_id bigint;
                    has_mandatory_failure boolean;
                    has_mandatory_incomplete boolean;
                    expected_functional_status text;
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

                    IF NOT FOUND OR unit_status NOT IN ('AVAILABLE', 'QUARANTINED')
                       OR unit_shop_id IS DISTINCT FROM NEW.shop_id THEN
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
                    ) INTO has_mandatory_failure;

                    SELECT EXISTS (
                        SELECT 1
                        FROM jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
                        JOIN jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
                          ON result_item.value ->> 'item_id' = required_item.value ->> 'item_id'
                        WHERE required_item.value ->> 'required' = 'true'
                          AND result_item.value ->> 'result' = 'NOT_TESTED'
                    ) INTO has_mandatory_incomplete;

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

                CREATE TRIGGER trg_validate_refurbished_unit_inspection_snapshot
                BEFORE INSERT ON refurbished_unit_inspection
                FOR EACH ROW
                EXECUTE FUNCTION validate_refurbished_unit_inspection_snapshot();

                CREATE OR REPLACE FUNCTION reject_refurbished_unit_history_mutation()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                    RAISE EXCEPTION 'RefurbishedUnit audit and inspection evidence is append-only'
                        USING ERRCODE = '23514';
                END;
                $$;

                CREATE TRIGGER trg_refurbished_unit_inspection_immutable
                BEFORE UPDATE OR DELETE ON refurbished_unit_inspection
                FOR EACH ROW
                EXECUTE FUNCTION reject_refurbished_unit_history_mutation();

                INSERT INTO shop (id, company_id, is_active) VALUES (1, 1, true);
                INSERT INTO product_category
                    (id, company_id, name, code, is_active, created_at, updated_at)
                VALUES (1, 1, 'Computer', 'COMPUTER', true, now(), now());
                INSERT INTO catalog_item
                    (id, company_id, kind, name, list_price, product_category_id,
                     inventory_tracking_mode, is_serialized_unit_product,
                     requires_bad_sector_count, is_active, created_at, updated_at)
                VALUES (1, 1, 'PRODUCT', 'Refurbished Computer', 100,
                        1, 'SERIALIZED_UNIT', true, false, true, now(), now());
                INSERT INTO employee
                    (id, company_id, employee_code, password_hash, is_active, created_at, updated_at)
                VALUES (1, 1, 'EMP001', 'unused', true, now(), now());
                INSERT INTO refurbished_condition_grade
                    (id, company_id, code, name, is_active)
                VALUES (1, 1, 'B', 'Good', true);
                INSERT INTO refurbished_unit
                    (id, company_id, product_catalog_item_id, current_shop_id,
                     asset_code, brand, model, condition_grade_id,
                     functional_test_status, status, acquisition_date,
                     acquisition_cost, sale_price, created_at, updated_at, version,
                     known_cosmetic_defects)
                VALUES (1, 1, 1, 1, 'refurb-000001', 'Test Brand', 'Test Model',
                        1, 'NOT_TESTED', 'AVAILABLE', DATE '2026-01-01',
                        10, 20, now(), now(), 1, 'Missing charger');
                INSERT INTO refurbished_inspection_checklist
                    (id, company_id, product_category_id, version, items_json,
                     is_active, created_at, updated_at)
                VALUES
                    (1, 1, 1, 'v1',
                     '[
                       { "item_id": "power", "name": "Power on", "required": true, "display_order": 1 },
                       { "item_id": "screen", "name": "Screen", "required": false, "display_order": 2 }
                     ]'::jsonb,
                     true, now(), now());
                INSERT INTO refurbished_unit_accessory
                    (id, company_id, refurbished_unit_id, name, status, notes,
                     display_order, created_at, updated_at)
                VALUES (1, 1, 1, 'Charger', 'MISSING', 'Missing charger', 1, now(), now());
                """;
            await createTables.ExecuteNonQueryAsync();
        }
        catch
        {
            await DropFixtureAsync(new Fixture(schema, connectionString, 1, 1, 1, 1));
            throw;
        }

        return new Fixture(schema, connectionString, 1, 1, 1, 1);
    }

    private static async Task AssertSnapshotRejectedAsync(
        string connectionString,
        string requiredSnapshot,
        string resultsSnapshot,
        string functionalStatus)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO refurbished_unit_inspection
                (company_id, refurbished_unit_id, shop_id, employee_id,
                 condition_grade_id, functional_test_status, checklist_version,
                 required_item_configuration_snapshot_json, checklist_results_json,
                 known_cosmetic_defects, missing_accessories_json, inspected_at, notes)
            VALUES
                (1, 1, 1, 1, 1, @functional_status, 'v1',
                 @required_snapshot::jsonb, @results_snapshot::jsonb,
                 'Missing charger', '[]'::jsonb, now(), 'Direct SQL integrity test')
            """;
        command.Parameters.AddWithValue("functional_status", functionalStatus);
        command.Parameters.AddWithValue("required_snapshot", requiredSnapshot);
        command.Parameters.AddWithValue("results_snapshot", resultsSnapshot);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => command.ExecuteNonQueryAsync());

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.Contains("Inspection", exception.MessageText, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task AssertInspectionEvidenceMutationRejectedAsync(
        string connectionString,
        string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => command.ExecuteNonQueryAsync());

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.Contains("append-only", exception.MessageText, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task DropFixtureAsync(Fixture fixture)
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        await using var admin = new NpgsqlConnection(baseConnectionString);
        await admin.OpenAsync();
        await using var drop = admin.CreateCommand();
        drop.CommandText = $"DROP SCHEMA IF EXISTS \"{fixture.Schema}\" CASCADE";
        await drop.ExecuteNonQueryAsync();
    }

    private sealed record InspectionSnapshot(
        long Id,
        string ChecklistVersion,
        string FunctionalTestStatus,
        string RequiredSnapshot,
        string ResultsSnapshot,
        string KnownCosmeticDefects,
        string MissingAccessoriesSnapshot,
        string UnitStatus,
        string UnitFunctionalStatus,
        string UnitKnownCosmeticDefects);

    private sealed record Fixture(
        string Schema,
        string ConnectionString,
        long CompanyId,
        long ShopId,
        long EmployeeId,
        long UnitId);

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }
}
