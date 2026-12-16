namespace PcHouseStore.Infrastructure.Persistence.Entities;

public sealed class PaymentMethodRecord
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Family { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool RequiresReference { get; set; }
    public bool AffectsDrawer { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class ShopPaymentMethodRecord
{
    public long Id { get; set; }
    public long ShopId { get; set; }
    public long PaymentMethodId { get; set; }
    public bool Enabled { get; set; }
    public string? ProviderConfigRef { get; set; }
}
