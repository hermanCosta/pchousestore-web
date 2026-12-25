namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class ProductAttributeDefinitionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProductCategoryId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DataType { get; set; } = "TEXT";
    public string? UnitOfMeasure { get; set; }
    public string? ValidationJson { get; set; }
    public string? AllowedOptionsJson { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsRequired { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class RefurbishedUnitAttributeValueRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RefurbishedUnitId { get; set; }
    public long ProductAttributeDefinitionId { get; set; }
    public string? TextValue { get; set; }
    public decimal? NumberValue { get; set; }
    public bool? BooleanValue { get; set; }
    public DateOnly? DateValue { get; set; }
    public string? OptionValue { get; set; }
}
