using LoyaltyCloud.Domain.Common;

namespace LoyaltyCloud.Domain.Entities;

/// <summary>Current, explicit permission for optional promotional Wallet messages.</summary>
public sealed class CustomerMarketingConsent : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public bool IsOptedIn { get; private set; }
    public DateTime ChangedAtUtc { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string PolicyVersion { get; private set; } = string.Empty;

    private CustomerMarketingConsent() { }

    public CustomerMarketingConsent(Guid id, Guid tenantId, Guid customerId, bool optedIn,
        DateTime changedAtUtc, string source, string policyVersion) : base(id)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty) throw new ArgumentException("Tenant y cliente son obligatorios.");
        TenantId = tenantId;
        CustomerId = customerId;
        Set(optedIn, changedAtUtc, source, policyVersion);
    }

    public void Set(bool optedIn, DateTime changedAtUtc, string source, string policyVersion)
    {
        IsOptedIn = optedIn;
        ChangedAtUtc = changedAtUtc;
        Source = source;
        PolicyVersion = policyVersion;
    }
}
