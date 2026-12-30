namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class StoredImageRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public byte[] Content { get; set; } = [];
    public byte[] Sha256 { get; set; } = [];
    public long LengthBytes { get; set; }
    public long UploadedByEmployeeId { get; set; }
    public DateTime UploadedAt { get; set; }
}

public sealed class RefurbishedUnitImageRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RefurbishedUnitId { get; set; }
    public long OriginalStoredImageId { get; set; }
    public long ProcessedStoredImageId { get; set; }
    public int DisplayOrder { get; set; }
    public DateTime AddedAt { get; set; }
}
