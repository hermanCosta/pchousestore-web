using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Refurbished.Images;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class RefurbishedUnitImagePersistenceTests
{
    [PostgreSqlFact]
    public async Task UploadAsync_RejectsImageHashMismatchBeforePersistingEitherRepresentation()
    {
        var fixture = await CreateFixtureAsync();
        try
        {
            await using var context = CreateContext(fixture.ConnectionString);
            var repository = new RefurbishedUnitImageUploadRepository(
                context, new TestShopSession(fixture.CompanyId, fixture.ShopId), TimeProvider.System);
            var image = Image(19) with { OriginalSha256 = new byte[32] };

            var exception = await Assert.ThrowsAsync<RefurbishedUnitImageUploadException>(() =>
                repository.UploadAsync(fixture.UnitId, image, Actor(fixture.EmployeeId)));

            Assert.Equal("invalid_processed_image", exception.Code);
            Assert.Empty(await context.StoredImages.ToListAsync());
            Assert.Empty(await context.RefurbishedUnitImages.ToListAsync());
        }
        finally
        {
            await DropFixtureAsync(fixture);
        }
    }

    [PostgreSqlFact]
    public async Task UploadAsync_ConcurrentUploadsCannotExceedTenImagesPerUnit()
    {
        var fixture = await CreateFixtureAsync();
        try
        {
            await using (var context = CreateContext(fixture.ConnectionString))
            {
                var repository = new RefurbishedUnitImageUploadRepository(
                    context, new TestShopSession(fixture.CompanyId, fixture.ShopId), TimeProvider.System);
                for (var index = 0; index < 9; index++)
                    await repository.UploadAsync(fixture.UnitId, Image(index), Actor(fixture.EmployeeId));
            }

            async Task<Exception?> AttemptUploadAsync(int index)
            {
                await using var context = CreateContext(fixture.ConnectionString);
                var repository = new RefurbishedUnitImageUploadRepository(
                    context, new TestShopSession(fixture.CompanyId, fixture.ShopId), TimeProvider.System);
                try
                {
                    await repository.UploadAsync(fixture.UnitId, Image(index), Actor(fixture.EmployeeId));
                    return null;
                }
                catch (Exception exception)
                {
                    return exception;
                }
            }

            var outcomes = await Task.WhenAll(AttemptUploadAsync(20), AttemptUploadAsync(21));

            Assert.Single(outcomes, exception => exception is null);
            var rejected = Assert.Single(outcomes.Where(exception => exception is not null));
            var uploadException = Assert.IsType<RefurbishedUnitImageUploadException>(rejected);
            Assert.Equal("image_limit_reached", uploadException.Code);

            await using var verification = CreateContext(fixture.ConnectionString);
            Assert.Equal(10, await verification.RefurbishedUnitImages.CountAsync());
            Assert.Equal(20, await verification.StoredImages.CountAsync());
            var displayOrders = await verification.RefurbishedUnitImages
                .OrderBy(image => image.DisplayOrder)
                .Select(image => image.DisplayOrder)
                .ToArrayAsync();
            Assert.Equal(Enumerable.Range(0, 10), displayOrders);
        }
        finally
        {
            await DropFixtureAsync(fixture);
        }
    }

    [PostgreSqlFact]
    public async Task PostgreSql_RejectsUpdatesAndDeletesOfStoredImageAndOwnershipEvidence()
    {
        var fixture = await CreateFixtureAsync();
        try
        {
            await using (var context = CreateContext(fixture.ConnectionString))
            {
                var repository = new RefurbishedUnitImageUploadRepository(
                    context, new TestShopSession(fixture.CompanyId, fixture.ShopId), TimeProvider.System);
                await repository.UploadAsync(fixture.UnitId, Image(15), Actor(fixture.EmployeeId));
            }

            long originalImageId;
            long processedImageId;
            await using (var connection = new NpgsqlConnection(fixture.ConnectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT original_stored_image_id, processed_stored_image_id
                    FROM refurbished_unit_image
                    """;
                await using var reader = await command.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                originalImageId = reader.GetInt64(0);
                processedImageId = reader.GetInt64(1);
                Assert.False(await reader.ReadAsync());
            }

            foreach (var imageId in new[] { originalImageId, processedImageId })
            {
                await AssertEvidenceMutationRejectedAsync(
                    fixture.ConnectionString,
                    $"UPDATE stored_image SET content = decode('00', 'hex') WHERE id = {imageId}");
                await AssertEvidenceMutationRejectedAsync(
                    fixture.ConnectionString,
                    $"DELETE FROM stored_image WHERE id = {imageId}");
            }

            await AssertEvidenceMutationRejectedAsync(
                fixture.ConnectionString,
                "UPDATE refurbished_unit_image SET display_order = display_order + 1");
            await AssertEvidenceMutationRejectedAsync(
                fixture.ConnectionString,
                "DELETE FROM refurbished_unit_image");

            await using var verification = new NpgsqlConnection(fixture.ConnectionString);
            await verification.OpenAsync();
            await using var verify = verification.CreateCommand();
            verify.CommandText = """
                SELECT
                    (SELECT count(*) FROM stored_image) AS stored_image_count,
                    (SELECT count(*) FROM refurbished_unit_image) AS ownership_count
                """;
            await using var result = await verify.ExecuteReaderAsync();
            Assert.True(await result.ReadAsync());
            Assert.Equal(2L, result.GetInt64(0));
            Assert.Equal(1L, result.GetInt64(1));
        }
        finally
        {
            await DropFixtureAsync(fixture);
        }
    }

    private static async Task AssertEvidenceMutationRejectedAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => command.ExecuteNonQueryAsync());

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.Contains("immutable", exception.MessageText, StringComparison.OrdinalIgnoreCase);
    }

    [PostgreSqlFact]
    public async Task UploadAsync_OwnershipInsertFailureRollsBackBothStoredRepresentations()
    {
        var fixture = await CreateFixtureAsync();
        try
        {
            await using (var context = CreateContext(fixture.ConnectionString))
            {
                await context.Database.OpenConnectionAsync();
                await using var command = context.Database.GetDbConnection().CreateCommand();
                command.CommandText = """
                    CREATE FUNCTION fail_refurbished_image_ownership() RETURNS trigger
                    LANGUAGE plpgsql AS $$
                    BEGIN
                        RAISE EXCEPTION 'injected refurbished image ownership failure';
                    END;
                    $$;
                    CREATE TRIGGER trg_test_fail_refurbished_image_ownership
                    BEFORE INSERT ON refurbished_unit_image
                    FOR EACH ROW EXECUTE FUNCTION fail_refurbished_image_ownership();
                    """;
                await command.ExecuteNonQueryAsync();
                await context.Database.CloseConnectionAsync();

                var repository = new RefurbishedUnitImageUploadRepository(
                    context, new TestShopSession(fixture.CompanyId, fixture.ShopId), TimeProvider.System);
                var exception = await Assert.ThrowsAsync<DbUpdateException>(() =>
                    repository.UploadAsync(fixture.UnitId, Image(30), Actor(fixture.EmployeeId)));
                Assert.IsType<PostgresException>(exception.InnerException);
                context.ChangeTracker.Clear();
                Assert.Empty(await context.StoredImages.ToListAsync());
                Assert.Empty(await context.RefurbishedUnitImages.ToListAsync());
            }
        }
        finally
        {
            await DropFixtureAsync(fixture);
        }
    }

    [PostgreSqlFact]
    public async Task ImageQueryRepository_DoesNotExposeImagesAcrossCompanyOrActiveShopBoundary()
    {
        var fixture = await CreateFixtureAsync(includeSecondShop: true);
        try
        {
            long imageId;
            await using (var context = CreateContext(fixture.ConnectionString))
            {
                var upload = new RefurbishedUnitImageUploadRepository(
                    context, new TestShopSession(fixture.CompanyId, fixture.ShopId), TimeProvider.System);
                var uploaded = await upload.UploadAsync(fixture.UnitId, Image(40), Actor(fixture.EmployeeId));
                imageId = long.Parse(uploaded.ImageId, System.Globalization.CultureInfo.InvariantCulture);
            }

            await using var queryContext = CreateContext(fixture.ConnectionString);
            var query = new RefurbishedUnitImageQueryRepository(queryContext);

            var wrongShop = await query.GetAsync(
                fixture.CompanyId, fixture.SecondShopId, fixture.UnitId, imageId, original: false);
            var wrongCompany = await query.GetAsync(
                fixture.SecondCompanyId, fixture.ShopId, fixture.UnitId, imageId, original: false);
            var correctShop = await query.GetAsync(
                fixture.CompanyId, fixture.ShopId, fixture.UnitId, imageId, original: false);

            Assert.Null(wrongShop);
            Assert.Null(wrongCompany);
            Assert.NotNull(correctShop);
            Assert.Equal("image/webp", correctShop.ContentType);
            Assert.Equal(Image(40).ProcessedContent, correctShop.Content);
        }
        finally
        {
            await DropFixtureAsync(fixture);
        }
    }

    private static RefurbishedUnitImageProcessingResult Image(int seed)
    {
        var original = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, (byte)seed };
        var processed = new byte[] { 0x52, 0x49, 0x46, 0x46, (byte)seed, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50 };
        return new RefurbishedUnitImageProcessingResult(
            true,
            original,
            "image/png",
            processed,
            "image/webp",
            1,
            1,
            System.Security.Cryptography.SHA256.HashData(original),
            System.Security.Cryptography.SHA256.HashData(processed),
            null,
            null);
    }

    private static ValidatedEmployee Actor(long employeeId) =>
        new(employeeId, "Integration Test Employee", "EMPLOYEE");

    private static PcHouseStoreDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new PcHouseStoreDbContext(options);
    }

    private static async Task<Fixture> CreateFixtureAsync(bool includeSecondShop = false)
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_refurbished_image_{Guid.NewGuid():N}";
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
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE company (
                    id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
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
                    id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    company_id bigint NOT NULL REFERENCES company(id),
                    code varchar(40) NOT NULL,
                    name varchar(200) NOT NULL,
                    address varchar(500) NULL,
                    phone varchar(40) NULL,
                    time_zone varchar(80) NOT NULL DEFAULT 'Europe/Dublin',
                    is_active boolean NOT NULL,
                    next_service_order_display_number bigint NOT NULL DEFAULT 1,
                    CONSTRAINT uq_shop_company_code UNIQUE(company_id, code),
                    CONSTRAINT ak_shop_id_company UNIQUE(id, company_id)
                );
                CREATE TABLE employee (
                    id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    company_id bigint NOT NULL REFERENCES company(id),
                    person_id bigint NULL,
                    employee_code varchar(40) NOT NULL,
                    password_hash varchar(512) NOT NULL,
                    is_active boolean NOT NULL,
                    must_change_password_at_next_use boolean NOT NULL DEFAULT false,
                    credential_version bigint NOT NULL DEFAULT 1,
                    created_at timestamptz NOT NULL,
                    updated_at timestamptz NOT NULL,
                    CONSTRAINT uq_employee_company_code UNIQUE(company_id, employee_code),
                    CONSTRAINT ak_employee_id_company UNIQUE(id, company_id)
                );
                CREATE TABLE refurbished_unit (
                    id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    company_id bigint NOT NULL,
                    product_catalog_item_id bigint NOT NULL DEFAULT 1,
                    is_serialized_unit_product boolean NOT NULL DEFAULT true,
                    current_shop_id bigint NULL,
                    asset_code varchar(32) NOT NULL DEFAULT 'refurb-000001',
                    manufacturer_name_normalized varchar(160) NULL,
                    serial_number_normalized varchar(160) NULL,
                    brand varchar(160) NOT NULL DEFAULT 'Test',
                    model varchar(160) NOT NULL DEFAULT 'Unit',
                    acquisition_source varchar(200) NULL,
                    acquisition_reference text NULL,
                    acquisition_notes text NULL,
                    condition_grade_id bigint NOT NULL DEFAULT 1,
                    functional_test_status varchar(24) NOT NULL DEFAULT 'NOT_TESTED',
                    status varchar(24) NOT NULL DEFAULT 'AVAILABLE',
                    description text NULL,
                    known_cosmetic_defects text NULL,
                    acquisition_date date NOT NULL DEFAULT DATE '2026-01-01',
                    acquisition_cost numeric(19,2) NOT NULL DEFAULT 10,
                    sale_price numeric(19,2) NOT NULL DEFAULT 20,
                    created_at timestamptz NOT NULL DEFAULT now(),
                    updated_at timestamptz NOT NULL DEFAULT now(),
                    version bigint NOT NULL DEFAULT 1,
                    CONSTRAINT ak_refurbished_unit_id_company UNIQUE(id, company_id)
                );
                CREATE TABLE stored_image (
                    id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    company_id bigint NOT NULL REFERENCES company(id),
                    content_type varchar(32) NOT NULL,
                    content bytea NOT NULL,
                    sha256 bytea NOT NULL,
                    length_bytes bigint NOT NULL,
                    uploaded_by_employee_id bigint NOT NULL,
                    uploaded_at timestamptz NOT NULL,
                    CONSTRAINT ak_stored_image_id_company UNIQUE(id, company_id),
                    CONSTRAINT fk_test_stored_image_employee_company
                        FOREIGN KEY(uploaded_by_employee_id, company_id)
                        REFERENCES employee(id, company_id),
                    CONSTRAINT ck_stored_image_length
                        CHECK(length_bytes BETWEEN 1 AND 5242880 AND length(content) = length_bytes),
                    CONSTRAINT ck_stored_image_sha256 CHECK(octet_length(sha256) = 32),
                    CONSTRAINT ck_stored_image_content_type
                        CHECK(content_type IN ('image/jpeg', 'image/png', 'image/webp'))
                );
                CREATE TABLE refurbished_unit_image (
                    id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    company_id bigint NOT NULL,
                    refurbished_unit_id bigint NOT NULL,
                    original_stored_image_id bigint NOT NULL,
                    processed_stored_image_id bigint NOT NULL,
                    display_order integer NOT NULL DEFAULT 0,
                    added_at timestamptz NOT NULL,
                    CONSTRAINT ak_refurbished_unit_image_id_company UNIQUE(id, company_id),
                    CONSTRAINT fk_refurbished_unit_image_unit_company
                        FOREIGN KEY(refurbished_unit_id, company_id)
                        REFERENCES refurbished_unit(id, company_id),
                    CONSTRAINT fk_refurbished_unit_image_original_stored_image_company
                        FOREIGN KEY(original_stored_image_id, company_id)
                        REFERENCES stored_image(id, company_id),
                    CONSTRAINT fk_refurbished_unit_image_processed_stored_image_company
                        FOREIGN KEY(processed_stored_image_id, company_id)
                        REFERENCES stored_image(id, company_id),
                    CONSTRAINT ck_refurbished_unit_image_distinct_representations
                        CHECK(original_stored_image_id <> processed_stored_image_id),
                    CONSTRAINT ck_refurbished_unit_image_display_order CHECK(display_order >= 0)
                );
                CREATE UNIQUE INDEX uq_refurbished_unit_image_original_stored_image
                    ON refurbished_unit_image(original_stored_image_id);
                CREATE UNIQUE INDEX uq_refurbished_unit_image_processed_stored_image
                    ON refurbished_unit_image(processed_stored_image_id);

                CREATE OR REPLACE FUNCTION enforce_refurbished_unit_image_limit()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    locked_unit_id BIGINT;
                    image_count INTEGER;
                BEGIN
                    SELECT id INTO locked_unit_id
                    FROM refurbished_unit
                    WHERE id = NEW.refurbished_unit_id
                      AND company_id = NEW.company_id
                    FOR UPDATE;

                    IF NOT FOUND THEN
                        RAISE EXCEPTION 'RefurbishedUnit was not found in the image Company'
                            USING ERRCODE = '23503';
                    END IF;

                    SELECT count(*) INTO image_count
                    FROM refurbished_unit_image
                    WHERE refurbished_unit_id = NEW.refurbished_unit_id
                      AND company_id = NEW.company_id;

                    IF image_count >= 10 THEN
                        RAISE EXCEPTION 'A RefurbishedUnit may have at most 10 images'
                            USING ERRCODE = '23514';
                    END IF;

                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER trg_refurbished_unit_image_limit
                BEFORE INSERT ON refurbished_unit_image
                FOR EACH ROW EXECUTE FUNCTION enforce_refurbished_unit_image_limit();

                CREATE OR REPLACE FUNCTION reject_refurbished_image_evidence_mutation()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                    RAISE EXCEPTION 'Stored image evidence is immutable'
                        USING ERRCODE = '23514';
                END;
                $$;
                CREATE TRIGGER trg_stored_image_immutable
                BEFORE UPDATE OR DELETE ON stored_image
                FOR EACH ROW EXECUTE FUNCTION reject_refurbished_image_evidence_mutation();
                CREATE TRIGGER trg_refurbished_unit_image_immutable
                BEFORE UPDATE OR DELETE ON refurbished_unit_image
                FOR EACH ROW EXECUTE FUNCTION reject_refurbished_image_evidence_mutation();
                """;
            await command.ExecuteNonQueryAsync();

            await using var seed = connection.CreateCommand();
            seed.CommandText = """
                INSERT INTO company (name, address, contact_one, is_active)
                VALUES ('Image Test Company', 'Test Address', 'Test Contact', true),
                       ('Other Image Company', 'Other Address', 'Other Contact', true);
                INSERT INTO shop (company_id, code, name, is_active)
                VALUES (1, 'IMAGE-ONE', 'Image Shop', true),
                       (1, 'IMAGE-TWO', 'Second Image Shop', true),
                       (2, 'OTHER-ONE', 'Other Company Shop', true);
                INSERT INTO employee (company_id, employee_code, password_hash, is_active, created_at, updated_at)
                VALUES (1, 'image-employee', 'unused', true, now(), now());
                INSERT INTO refurbished_unit (company_id, current_shop_id)
                VALUES (1, 1);
                """;
            await seed.ExecuteNonQueryAsync();

            return new Fixture(schema, connectionString, 1, 1, 1, 1, 2, 2);
        }
        catch
        {
            await DropFixtureAsync(new Fixture(schema, connectionString, 1, 1, 1, 1, 2, 2));
            throw;
        }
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
        long ShopId,
        long EmployeeId,
        long UnitId,
        long SecondShopId,
        long SecondCompanyId);

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }
}
