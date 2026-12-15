namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class ProductExternalReferenceRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProductCatalogItemId { get; set; }
    public string Url { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}

public sealed class ManualPartsToBuyReferenceRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ShopId { get; set; }
    public long ManualPartToBuyId { get; set; }
    public string Url { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}
