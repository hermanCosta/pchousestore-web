using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class RefurbishedUnitDetailsQueryTests
{
    [PostgreSqlFact]
    public async Task GetAsync_ReturnsOnlyCompanyAndUnitInspectionsInNewestFirstOrderWithSafeEmployeeAttribution()
    {
        var fixture = await CreateFixtureAsync();
        try
        {
            await using var context = CreateContext(fixture.ConnectionString);
            var repository = new RefurbishedUnitDetailsRepository(context);

            var details = await repository.GetAsync(fixture.CompanyId, fixture.UnitId);

            Assert.NotNull(details);
            Assert.Equal("Test Computer", details.ProductName);
            Assert.Equal("Computer", details.ProductCategory);
            Assert.Equal(3, details.Inspections.Count);

            var newestFirst = details.Inspections;
            Assert.Equal(new long[] { 1, 2, 5 }, newestFirst.Select(x => x.Id));
            Assert.Equal(
                new[] { "Alex Employee", "Employee #2", "Employee #4" },
                newestFirst.Select(x => x.EmployeeName));
            Assert.Equal(
                new[] { "Dublin Central", "Cork Central", "Dublin Central" },
                newestFirst.Select(x => x.ShopName));
            Assert.Equal(new long[] { 1, 2, 1 }, newestFirst.Select(x => x.ShopId));
            Assert.Equal(new[] { "v3", "v2", "v1" }, newestFirst.Select(x => x.ChecklistVersion));
            Assert.All(newestFirst, inspection =>
            {
                Assert.Equal("B", inspection.GradeCode);
                Assert.Equal("PASSED", inspection.FunctionalTestStatus);
                Assert.Contains("item_id", inspection.RequiredItemConfigurationSnapshotJson, StringComparison.Ordinal);
                Assert.Contains("result", inspection.ChecklistResultsJson, StringComparison.Ordinal);
            });

            Assert.Collection(details.Attributes,
                attribute =>
                {
                    Assert.Equal("RAM", attribute.Code);
                    Assert.Equal("16", attribute.TextValue);
                });
            Assert.Collection(details.Accessories,
                accessory =>
                {
                    Assert.Equal("Power adapter", accessory.Name);
                    Assert.Equal("INCLUDED", accessory.Status);
                    Assert.Equal(0, accessory.DisplayOrder);
                });
            Assert.Collection(details.Events,
                entry =>
                {
                    Assert.Equal(11, entry.Id);
                    Assert.Equal("REGISTERED", entry.EventType);
                    Assert.Equal("Unit registered", entry.Reason);
                });
            Assert.Collection(details.AcquisitionCostHistory,
                entry =>
                {
                    Assert.Equal(21, entry.Id);
                    Assert.Equal(10m, entry.NewAmount);
                    Assert.Equal(1, entry.EmployeeId);
                });
            Assert.Collection(details.SalePriceHistory,
                entry =>
                {
                    Assert.Equal(31, entry.Id);
                    Assert.Equal(20m, entry.NewAmount);
                    Assert.Equal(1, entry.EmployeeId);
                });
            Assert.Collection(details.Images,
                image =>
                {
                    Assert.Equal(41, image.Id);
                    Assert.Equal("image/webp", image.ContentType);
                    Assert.Equal(128, image.LengthBytes);
                    Assert.Equal(0, image.DisplayOrder);
                });
        }
        finally
        {
            await DropFixtureAsync(fixture);
        }
    }

    [PostgreSqlFact]
    public async Task GetAsync_ReturnsNullWhenUnitDoesNotBelongToRequestedCompany()
    {
        var fixture = await CreateFixtureAsync();
        try
        {
            await using var context = CreateContext(fixture.ConnectionString);
            var repository = new RefurbishedUnitDetailsRepository(context);

            var details = await repository.GetAsync(fixture.OtherCompanyId, fixture.UnitId);

            Assert.Null(details);
        }
        finally
        {
            await DropFixtureAsync(fixture);
        }
    }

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

        var schema = $"pc_house_store_refurbished_details_{Guid.NewGuid():N}";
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

        var fixture = new Fixture(schema, connectionString, 1, 2, 1);
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var createTables = connection.CreateCommand();
            createTables.CommandText = """
                CREATE TABLE company (
                    id bigint PRIMARY KEY,
                    name varchar(200) NOT NULL,
                    address text NOT NULL,
                    contact_one text NOT NULL,
                    contact_two text NULL,
                    email text NULL,
                    country_code varchar(2) NOT NULL DEFAULT 'IE',
                    default_currency_code character(3) NOT NULL DEFAULT 'EUR',
                    time_zone varchar(80) NOT NULL DEFAULT 'Europe/Dublin',
                    is_active boolean NOT NULL
                );
                CREATE TABLE shop (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    code varchar(40) NOT NULL,
                    name varchar(200) NOT NULL,
                    address varchar(500) NULL,
                    phone varchar(40) NULL,
                    time_zone varchar(80) NOT NULL DEFAULT 'Europe/Dublin',
                    is_active boolean NOT NULL,
                    next_service_order_display_number bigint NOT NULL DEFAULT 1
                );
                CREATE TABLE person (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    first_name text NOT NULL,
                    last_name text NOT NULL,
                    contact_no text NOT NULL,
                    email text NULL
                );
                CREATE TABLE employee (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    person_id bigint NULL,
                    employee_code varchar(40) NOT NULL,
                    password_hash varchar(512) NOT NULL,
                    is_active boolean NOT NULL,
                    must_change_password_at_next_use boolean NOT NULL DEFAULT false,
                    credential_version bigint NOT NULL DEFAULT 1,
                    created_at timestamptz NOT NULL,
                    updated_at timestamptz NOT NULL
                );
                CREATE TABLE product_category (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    parent_category_id bigint NULL,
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
                CREATE TABLE product_attribute_definition (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    product_category_id bigint NOT NULL,
                    code varchar(60) NOT NULL,
                    name varchar(120) NOT NULL,
                    data_type varchar(16) NOT NULL,
                    unit_of_measure varchar(32) NULL,
                    validation_json jsonb NULL,
                    allowed_options_json jsonb NULL,
                    display_order integer NOT NULL,
                    is_required boolean NOT NULL,
                    is_active boolean NOT NULL
                );
                CREATE TABLE refurbished_unit_attribute_value (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    refurbished_unit_id bigint NOT NULL,
                    product_attribute_definition_id bigint NOT NULL,
                    text_value text NULL,
                    number_value numeric(19,4) NULL,
                    boolean_value boolean NULL,
                    date_value date NULL,
                    option_value varchar(200) NULL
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
                CREATE TABLE refurbished_unit_event (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    refurbished_unit_id bigint NOT NULL,
                    employee_id bigint NOT NULL,
                    event_type varchar(32) NOT NULL,
                    occurred_at timestamptz NOT NULL,
                    reason varchar(500) NOT NULL,
                    before_json jsonb NULL,
                    after_json jsonb NULL
                );
                CREATE TABLE refurbished_unit_acquisition_cost_history (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    refurbished_unit_id bigint NOT NULL,
                    employee_id bigint NOT NULL,
                    previous_amount numeric(19,2) NULL,
                    new_amount numeric(19,2) NOT NULL,
                    recorded_at timestamptz NOT NULL,
                    reason varchar(500) NULL
                );
                CREATE TABLE refurbished_unit_sale_price_history (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    refurbished_unit_id bigint NOT NULL,
                    employee_id bigint NOT NULL,
                    previous_amount numeric(19,2) NULL,
                    new_amount numeric(19,2) NOT NULL,
                    recorded_at timestamptz NOT NULL,
                    reason varchar(500) NULL
                );
                CREATE TABLE refurbished_unit_inspection (
                    id bigint PRIMARY KEY,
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
                CREATE TABLE stored_image (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    content_type varchar(32) NOT NULL,
                    content bytea NOT NULL,
                    sha256 bytea NOT NULL,
                    length_bytes bigint NOT NULL,
                    uploaded_by_employee_id bigint NOT NULL,
                    uploaded_at timestamptz NOT NULL
                );
                CREATE TABLE refurbished_unit_image (
                    id bigint PRIMARY KEY,
                    company_id bigint NOT NULL,
                    refurbished_unit_id bigint NOT NULL,
                    original_stored_image_id bigint NOT NULL,
                    processed_stored_image_id bigint NOT NULL,
                    display_order integer NOT NULL,
                    added_at timestamptz NOT NULL
                );
                """;
            await createTables.ExecuteNonQueryAsync();

            await using var seed = connection.CreateCommand();
            seed.CommandText = """
                INSERT INTO company (id, name, address, contact_one, is_active)
                VALUES
                    (1, 'Primary Company', 'Address 1', 'Contact 1', true),
                    (2, 'Other Company', 'Address 2', 'Contact 2', true);

                INSERT INTO shop (id, company_id, code, name, is_active)
                VALUES
                    (1, 1, 'DUB', 'Dublin Central', true),
                    (2, 1, 'CRK', 'Cork Central', true),
                    (3, 2, 'OTH', 'Other Company Shop', true);

                INSERT INTO person (id, company_id, first_name, last_name, contact_no)
                VALUES
                    (1, 1, 'Alex', 'Employee', '+35311111111'),
                    (2, 2, 'Foreign', 'Person', '+35322222222');

                INSERT INTO employee
                    (id, company_id, person_id, employee_code, password_hash, is_active, created_at, updated_at)
                VALUES
                    (1, 1, 1, 'EMP001', 'unused', true, now(), now()),
                    (2, 1, NULL, 'EMP002', 'unused', true, now(), now()),
                    (3, 2, 2, 'EMP003', 'unused', true, now(), now()),
                    (4, 1, 2, 'EMP004', 'unused', true, now(), now());

                INSERT INTO product_category
                    (id, company_id, name, code, is_active, created_at, updated_at)
                VALUES
                    (1, 1, 'Computer', 'COMPUTER', true, now(), now()),
                    (2, 2, 'Other Category', 'OTHER', true, now(), now());

                INSERT INTO catalog_item
                    (id, company_id, kind, name, list_price, product_category_id,
                     inventory_tracking_mode, is_serialized_unit_product,
                     requires_bad_sector_count, is_active, created_at, updated_at)
                VALUES
                    (1, 1, 'PRODUCT', 'Test Computer', 100, 1, 'SERIALIZED_UNIT', true, false, true, now(), now()),
                    (2, 2, 'PRODUCT', 'Other Computer', 100, 2, 'SERIALIZED_UNIT', true, false, true, now(), now());

                INSERT INTO refurbished_condition_grade (id, company_id, code, name, is_active)
                VALUES (1, 1, 'B', 'Good', true), (2, 2, 'A', 'Excellent', true);

                INSERT INTO refurbished_unit
                    (id, company_id, product_catalog_item_id, current_shop_id, asset_code,
                     brand, model, condition_grade_id, functional_test_status, status,
                     acquisition_date, acquisition_cost, sale_price, created_at, updated_at, version)
                VALUES
                    (1, 1, 1, 1, 'refurb-000001', 'Test Brand', 'Test Model', 1, 'PASSED', 'AVAILABLE',
                     DATE '2026-01-01', 10, 20, now(), now(), 1),
                    (2, 1, 1, 1, 'refurb-000002', 'Test Brand', 'Other Model', 1, 'PASSED', 'AVAILABLE',
                     DATE '2026-01-02', 10, 20, now(), now(), 1);

                INSERT INTO refurbished_unit_inspection
                    (id, company_id, refurbished_unit_id, shop_id, employee_id, condition_grade_id,
                     functional_test_status, checklist_version, required_item_configuration_snapshot_json,
                     checklist_results_json, known_cosmetic_defects, missing_accessories_json, inspected_at, notes)
                VALUES
                    (1, 1, 1, 1, 1, 1, 'PASSED', 'v3',
                     '[{"item_id":"power","name":"Power","required":true,"display_order":1}]',
                     '[{"item_id":"power","name":"Power","required":true,"display_order":1,"result":"PASS","notes":null}]',
                     '', '[]', TIMESTAMPTZ '2026-12-28 10:00:00+00', 'Newest inspection'),
                    (2, 1, 1, 2, 2, 1, 'PASSED', 'v2',
                     '[{"item_id":"screen","name":"Screen","required":true,"display_order":1}]',
                     '[{"item_id":"screen","name":"Screen","required":true,"display_order":1,"result":"PASS","notes":null}]',
                     '', '[]', TIMESTAMPTZ '2026-12-27 10:00:00+00', 'Older inspection'),
                    (3, 2, 1, 3, 3, 2, 'FAILED', 'foreign',
                     '[{"item_id":"foreign","name":"Foreign","required":true,"display_order":1}]',
                     '[{"item_id":"foreign","name":"Foreign","required":true,"display_order":1,"result":"FAIL","notes":null}]',
                     '', '[]', TIMESTAMPTZ '2026-12-30 10:00:00+00', 'Foreign Company row'),
                    (4, 1, 2, 1, 1, 1, 'PASSED', 'other-unit',
                     '[{"item_id":"other","name":"Other","required":true,"display_order":1}]',
                     '[{"item_id":"other","name":"Other","required":true,"display_order":1,"result":"PASS","notes":null}]',
                     '', '[]', TIMESTAMPTZ '2026-12-31 10:00:00+00', 'Other unit row'),
                    (5, 1, 1, 1, 4, 1, 'PASSED', 'v1',
                     '[{"item_id":"camera","name":"Camera","required":false,"display_order":1}]',
                     '[{"item_id":"camera","name":"Camera","required":false,"display_order":1,"result":"NOT_TESTED","notes":"Not applicable"}]',
                     '', '[]', TIMESTAMPTZ '2026-12-26 10:00:00+00', 'Fallback attribution');

                INSERT INTO product_attribute_definition
                    (id, company_id, product_category_id, code, name, data_type, display_order, is_required, is_active)
                VALUES
                    (1, 1, 1, 'RAM', 'RAM', 'TEXT', 1, true, true),
                    (2, 2, 2, 'FOREIGN', 'Foreign attribute', 'TEXT', 1, true, true),
                    (3, 1, 2, 'WRONG_CATEGORY', 'Wrong category attribute', 'TEXT', 2, false, true);

                INSERT INTO refurbished_unit_attribute_value
                    (id, company_id, refurbished_unit_id, product_attribute_definition_id, text_value)
                VALUES
                    (1, 1, 1, 1, '16'),
                    (2, 2, 1, 2, 'foreign value'),
                    (3, 1, 1, 3, 'wrong category value'),
                    (4, 1, 2, 1, 'other unit value');

                INSERT INTO refurbished_unit_accessory
                    (id, company_id, refurbished_unit_id, name, status, display_order, created_at, updated_at)
                VALUES
                    (11, 1, 1, 'Power adapter', 'INCLUDED', 0, now(), now()),
                    (12, 2, 1, 'Foreign accessory', 'MISSING', 1, now(), now()),
                    (13, 1, 2, 'Other unit accessory', 'MISSING', 2, now(), now());

                INSERT INTO refurbished_unit_event
                    (id, company_id, refurbished_unit_id, employee_id, event_type, occurred_at, reason)
                VALUES
                    (11, 1, 1, 1, 'REGISTERED', TIMESTAMPTZ '2026-12-28 11:00:00+00', 'Unit registered'),
                    (12, 2, 1, 3, 'REGISTERED', TIMESTAMPTZ '2026-12-29 11:00:00+00', 'Foreign event'),
                    (13, 1, 2, 1, 'REGISTERED', TIMESTAMPTZ '2026-12-30 11:00:00+00', 'Other unit event');

                INSERT INTO refurbished_unit_acquisition_cost_history
                    (id, company_id, refurbished_unit_id, employee_id, new_amount, recorded_at, reason)
                VALUES
                    (21, 1, 1, 1, 10, TIMESTAMPTZ '2026-12-28 12:00:00+00', 'Initial acquisition'),
                    (22, 2, 1, 3, 999, TIMESTAMPTZ '2026-12-29 12:00:00+00', 'Foreign acquisition'),
                    (23, 1, 2, 1, 888, TIMESTAMPTZ '2026-12-30 12:00:00+00', 'Other unit acquisition');

                INSERT INTO refurbished_unit_sale_price_history
                    (id, company_id, refurbished_unit_id, employee_id, new_amount, recorded_at, reason)
                VALUES
                    (31, 1, 1, 1, 20, TIMESTAMPTZ '2026-12-28 13:00:00+00', 'Initial sale price'),
                    (32, 2, 1, 3, 999, TIMESTAMPTZ '2026-12-29 13:00:00+00', 'Foreign sale price'),
                    (33, 1, 2, 1, 888, TIMESTAMPTZ '2026-12-30 13:00:00+00', 'Other unit sale price');

                INSERT INTO stored_image
                    (id, company_id, content_type, content, sha256, length_bytes, uploaded_by_employee_id, uploaded_at)
                VALUES
                    (51, 1, 'image/jpeg', decode('ffd8ff', 'hex'), decode(repeat('00', 32), 'hex'), 3, 1, now()),
                    (52, 1, 'image/webp', decode('52494646', 'hex'), decode(repeat('11', 32), 'hex'), 128, 1, now()),
                    (53, 2, 'image/webp', decode('52494646', 'hex'), decode(repeat('22', 32), 'hex'), 256, 3, now());

                INSERT INTO refurbished_unit_image
                    (id, company_id, refurbished_unit_id, original_stored_image_id, processed_stored_image_id, display_order, added_at)
                VALUES
                    (41, 1, 1, 51, 52, 0, TIMESTAMPTZ '2026-12-28 14:00:00+00'),
                    (42, 2, 1, 53, 53, 1, TIMESTAMPTZ '2026-12-29 14:00:00+00'),
                    (43, 1, 2, 51, 52, 2, TIMESTAMPTZ '2026-12-30 14:00:00+00');
                """;
            await seed.ExecuteNonQueryAsync();
        }
        catch
        {
            await DropFixtureAsync(fixture);
            throw;
        }

        return fixture;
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

    private sealed record Fixture(
        string Schema,
        string ConnectionString,
        long CompanyId,
        long OtherCompanyId,
        long UnitId);
}
