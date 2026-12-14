using LoyaltyCloud.Domain.Common;

namespace LoyaltyCloud.Domain.Entities;

/// <summary>Immutable audit record of the choice presented to a customer.</summary>
public sealed class CustomerMarketingConsentEvent : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public bool IsOptedIn { get; private set; }
    public DateTime OccurredAtUtc { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string PolicyVersion { get; private set; } = string.Empty;

    private CustomerMarketingConsentEvent() { }

    public CustomerMarketingConsentEvent(Guid id, Guid tenantId, Guid customerId, bool optedIn,
        DateTime occurredAtUtc, string source, string policyVersion) : base(id)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty) throw new ArgumentException("Tenant y cliente son obligatorios.");
        TenantId = tenantId;
        CustomerId = customerId;
        IsOptedIn = optedIn;
        OccurredAtUtc = occurredAtUtc;
        Source = source;
        PolicyVersion = policyVersion;
    }
}
