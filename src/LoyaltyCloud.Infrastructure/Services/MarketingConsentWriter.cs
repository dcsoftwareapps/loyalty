using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LoyaltyCloud.Infrastructure.Services;

internal sealed class MarketingConsentWriter(AppDbContext db, ITenantContext tenantContext) : IMarketingConsentWriter
{
    public const string PolicyVersion = "wallet-promotions-v1";

    public async Task RecordAsync(Guid customerId, bool optedIn, string source, CancellationToken ct)
    {
        var tenantId = tenantContext.RequireTenantId();
        var customer = db.Customers.Local.FirstOrDefault(x => x.Id == customerId)
            ?? await db.Customers.SingleOrDefaultAsync(x => x.Id == customerId && x.TenantId == tenantId, ct);
        if (customer is null || customer.TenantId != tenantId)
            throw new ArgumentException("Cliente no encontrado en este negocio.");

        var now = DateTime.UtcNow;
        var current = await db.CustomerMarketingConsents.SingleOrDefaultAsync(x => x.CustomerId == customerId, ct);
        if (current is null)
            db.CustomerMarketingConsents.Add(new CustomerMarketingConsent(Guid.NewGuid(), tenantId,
                customerId, optedIn, now, source, PolicyVersion));
        else
            current.Set(optedIn, now, source, PolicyVersion);
        db.CustomerMarketingConsentEvents.Add(new CustomerMarketingConsentEvent(Guid.NewGuid(), tenantId,
            customerId, optedIn, now, source, PolicyVersion));
    }
}
