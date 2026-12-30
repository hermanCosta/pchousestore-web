using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Refurbished.Registration;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class RefurbishedUnitRegistrationRepository(
    PcHouseStoreDbContext dbContext,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IRefurbishedUnitRegistrationRepository
{
    public async Task<RefurbishedUnitRegisteredDto> RegisterAsync(
        RegisterRefurbishedUnitCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        var companyId = shopSession.CompanyId;
        var shopId = shopSession.ShopId;
        var now = timeProvider.GetUtcNow().UtcDateTime;

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

        var shopIsActive = await dbContext.Shops.AsNoTracking()
            .AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
        if (!shopIsActive)
            throw new RefurbishedUnitRegistrationException("shop_session_required", "The active ShopSession is no longer valid.", 401);

        var product = await dbContext.CatalogItems.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == command.ProductCatalogItemId && x.CompanyId == companyId, cancellationToken);
        if (product is null)
            throw NotFound("product_not_found", "Product was not found in this Company.", nameof(command.ProductCatalogItemId));
        if (!product.IsActive || product.Kind != "PRODUCT" || !product.IsSerializedUnitProduct || product.ProductCategoryId is null)
            throw RuleViolation("serialized_product_required", "The selected catalogue item must be an active serialized-unit Product.", nameof(command.ProductCatalogItemId));

        var gradeIsActive = await dbContext.RefurbishedConditionGrades.AsNoTracking()
            .AnyAsync(x => x.Id == command.ConditionGradeId && x.CompanyId == companyId && x.IsActive, cancellationToken);
        if (!gradeIsActive)
            throw NotFound("condition_grade_not_found", "An active condition grade was not found in this Company.", nameof(command.ConditionGradeId));

        var attributeInputs = command.Attributes ?? [];
        var attributeDefinitionIds = attributeInputs.Select(x => x.DefinitionId).ToArray();
        var definitions = attributeDefinitionIds.Length == 0
            ? new List<ProductAttributeDefinitionRecord>()
            : await dbContext.ProductAttributeDefinitions.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.ProductCategoryId == product.ProductCategoryId &&
                            x.IsActive && attributeDefinitionIds.Contains(x.Id))
                .ToListAsync(cancellationToken);
        if (definitions.Count != attributeInputs.Count)
            throw RuleViolation("attribute_definition_not_selectable", "One or more attribute definitions are inactive or do not belong to the selected Product category.", nameof(command.Attributes));

        var suppliedDefinitionIds = attributeInputs.Select(x => x.DefinitionId).ToHashSet();
        var requiredDefinitions = await dbContext.ProductAttributeDefinitions.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.ProductCategoryId == product.ProductCategoryId && x.IsActive && x.IsRequired)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        if (requiredDefinitions.Any(id => !suppliedDefinitionIds.Contains(id)))
            throw RuleViolation("required_attribute_missing", "All required attributes for the selected Product category must be supplied.", nameof(command.Attributes));

        foreach (var input in attributeInputs)
        {
            var definition = definitions.Single(x => x.Id == input.DefinitionId);
            var valid = definition.DataType switch
            {
                "TEXT" => input.TextValue is not null && input.NumberValue is null && input.BooleanValue is null && input.DateValue is null && input.OptionValue is null,
                "NUMBER" => input.TextValue is null && input.NumberValue.HasValue && input.BooleanValue is null && input.DateValue is null && input.OptionValue is null,
                "BOOLEAN" => input.TextValue is null && input.NumberValue is null && input.BooleanValue.HasValue && input.DateValue is null && input.OptionValue is null,
                "DATE" => input.TextValue is null && input.NumberValue is null && input.BooleanValue is null && input.DateValue.HasValue && input.OptionValue is null,
                "OPTION" => input.TextValue is null && input.NumberValue is null && input.BooleanValue is null && input.DateValue is null && input.OptionValue is not null,
                _ => false
            };
            if (!valid)
                throw RuleViolation("attribute_value_type_mismatch", $"Attribute '{definition.Name}' requires a {definition.DataType} value.", nameof(command.Attributes));
        }

        var unit = new RefurbishedUnitRecord
        {
            CompanyId = companyId,
            ProductCatalogItemId = product.Id,
            CurrentShopId = shopId,
            ManufacturerNameNormalized = command.ManufacturerName,
            SerialNumberNormalized = command.SerialNumber,
            Brand = command.Brand,
            Model = command.Model,
            AcquisitionSource = command.AcquisitionSource,
            AcquisitionReference = command.AcquisitionReference,
            AcquisitionNotes = command.AcquisitionNotes,
            ConditionGradeId = command.ConditionGradeId,
            FunctionalTestStatus = "NOT_TESTED",
            Status = "AVAILABLE",
            Description = command.Description,
            KnownCosmeticDefects = command.KnownCosmeticDefects,
            AcquisitionDate = command.AcquisitionDate,
            AcquisitionCost = command.AcquisitionCost,
            SalePrice = command.SalePrice,
            CreatedAt = now,
            UpdatedAt = now,
            Version = 1
        };
        dbContext.RefurbishedUnits.Add(unit);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is Npgsql.PostgresException postgres &&
            postgres.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation &&
            postgres.ConstraintName == "uq_refurbished_unit_company_manufacturer_serial")
        {
            dbContext.ChangeTracker.Clear();
            throw new RefurbishedUnitRegistrationException(
                "manufacturer_serial_conflict",
                "A RefurbishedUnit with this manufacturer and serial number already exists in the Company.",
                409,
                [new("serialNumber", "manufacturer_serial_conflict", "The manufacturer and serial number must be unique within the Company.")],
                exception);
        }

        dbContext.RefurbishedUnitAcquisitionCostHistory.Add(new RefurbishedUnitAcquisitionCostHistoryRecord
        {
            CompanyId = companyId,
            RefurbishedUnitId = unit.Id,
            EmployeeId = actor.EmployeeId,
            PreviousAmount = null,
            NewAmount = command.AcquisitionCost,
            RecordedAt = now,
            Reason = null
        });
        dbContext.RefurbishedUnitSalePriceHistory.Add(new RefurbishedUnitSalePriceHistoryRecord
        {
            CompanyId = companyId,
            RefurbishedUnitId = unit.Id,
            EmployeeId = actor.EmployeeId,
            PreviousAmount = null,
            NewAmount = command.SalePrice,
            RecordedAt = now,
            Reason = null
        });
        dbContext.RefurbishedUnitEvents.Add(new RefurbishedUnitEventRecord
        {
            CompanyId = companyId,
            RefurbishedUnitId = unit.Id,
            EmployeeId = actor.EmployeeId,
            EventType = "REGISTERED",
            OccurredAt = now,
            Reason = "Initial physical unit registration.",
            BeforeJson = null,
            AfterJson = JsonSerializer.Serialize(new
            {
                unit.AssetCode,
                unit.ProductCatalogItemId,
                unit.CurrentShopId,
                unit.Brand,
                unit.Model,
                unit.ConditionGradeId,
                unit.AcquisitionDate,
                unit.AcquisitionCost,
                unit.SalePrice,
                unit.Status,
                unit.FunctionalTestStatus
            })
        });

        if (attributeInputs.Count > 0)
        {
            dbContext.RefurbishedUnitAttributeValues.AddRange(attributeInputs.Select(input =>
                new RefurbishedUnitAttributeValueRecord
                {
                    CompanyId = companyId,
                    RefurbishedUnitId = unit.Id,
                    ProductAttributeDefinitionId = input.DefinitionId,
                    TextValue = input.TextValue,
                    NumberValue = input.NumberValue,
                    BooleanValue = input.BooleanValue,
                    DateValue = input.DateValue,
                    OptionValue = input.OptionValue
                }));
        }

        var accessories = command.Accessories ?? [];
        if (accessories.Count > 0)
        {
            dbContext.RefurbishedUnitAccessories.AddRange(accessories.Select((input, index) =>
                new RefurbishedUnitAccessoryRecord
                {
                    CompanyId = companyId,
                    RefurbishedUnitId = unit.Id,
                    Name = input.Name,
                    Status = input.Status,
                    Notes = input.Notes,
                    DisplayOrder = index,
                    CreatedAt = now,
                    UpdatedAt = now
                }));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new RefurbishedUnitRegisteredDto(
            unit.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            unit.AssetCode,
            unit.Status,
            unit.FunctionalTestStatus,
            unit.Brand,
            unit.Model,
            unit.AcquisitionDate,
            unit.AcquisitionCost,
            unit.SalePrice,
            unit.CreatedAt);
    }

    private static RefurbishedUnitRegistrationException NotFound(string code, string message, string field) =>
        new(code, message, 404, [new(field, code, message)]);

    private static RefurbishedUnitRegistrationException RuleViolation(string code, string message, string field) =>
        new(code, message, 422, [new(field, code, message)]);
}
