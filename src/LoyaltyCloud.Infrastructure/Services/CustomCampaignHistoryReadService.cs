using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LoyaltyCloud.Infrastructure.Services;

internal sealed class CustomCampaignHistoryReadService(AppDbContext db, ITenantContext tenant)
    : ICustomCampaignHistoryReadService
{
    public async Task<IReadOnlyDictionary<Guid, CustomCampaignDeliverySummaryDto>> GetDeliverySummariesAsync(
        IReadOnlyCollection<Guid> campaignIds, CancellationToken ct = default)
    {
        if (campaignIds.Count == 0) return new Dictionary<Guid, CustomCampaignDeliverySummaryDto>();
        var tenantId = tenant.RequireTenantId();
        var ids = campaignIds.Distinct().ToList();
        var rows = await (from notification in db.LoyaltyNotifications.AsNoTracking()
            join delivery in db.NotificationDeliveries.AsNoTracking()
                on new { notification.TenantId, Id = notification.Id }
                equals new { delivery.TenantId, Id = delivery.LoyaltyNotificationId }
            where notification.TenantId == tenantId && notification.CustomNotificationCampaignId.HasValue
                && ids.Contains(notification.CustomNotificationCampaignId.Value)
            group delivery by new { CampaignId = notification.CustomNotificationCampaignId, delivery.Channel }
            into groupRows
            select new
            {
                groupRows.Key.CampaignId,
                groupRows.Key.Channel,
                Cards = groupRows.Count(),
                Accepted = groupRows.Sum(x => x.PushesAccepted),
                Failed = groupRows.Count(x => x.Status == NotificationDeliveryStatus.Failed),
                Pending = groupRows.Count(x => x.Status == NotificationDeliveryStatus.Pending ||
                    x.Status == NotificationDeliveryStatus.Processing),
                Cancelled = groupRows.Count(x => x.Status == NotificationDeliveryStatus.Cancelled),
                Skipped = groupRows.Count(x => x.Status == NotificationDeliveryStatus.NoRecipients ||
                    x.Status == NotificationDeliveryStatus.Unsupported)
            }).ToListAsync(ct);

        var reasons = await (from notification in db.LoyaltyNotifications.AsNoTracking()
            join delivery in db.NotificationDeliveries.AsNoTracking()
                on new { notification.TenantId, Id = notification.Id }
                equals new { delivery.TenantId, Id = delivery.LoyaltyNotificationId }
            where notification.TenantId == tenantId && notification.CustomNotificationCampaignId.HasValue
                && ids.Contains(notification.CustomNotificationCampaignId.Value)
                && delivery.FailureReason != null
                && (delivery.Status == NotificationDeliveryStatus.Failed ||
                    delivery.Status == NotificationDeliveryStatus.Cancelled ||
                    delivery.Status == NotificationDeliveryStatus.NoRecipients ||
                    delivery.Status == NotificationDeliveryStatus.Unsupported)
            group delivery by new { CampaignId = notification.CustomNotificationCampaignId,
                delivery.Channel, delivery.FailureReason } into groupRows
            select new { groupRows.Key.CampaignId, groupRows.Key.Channel,
                Reason = groupRows.Key.FailureReason!, Count = groupRows.Count() }).ToListAsync(ct);

        var empty = new CustomCampaignProviderSummaryDto(0, 0, 0, 0, 0, 0);
        var summaries = new Dictionary<Guid, CustomCampaignDeliverySummaryDto>();
        foreach (var campaign in rows.GroupBy(x => x.CampaignId))
        {
            if (campaign.Key is not Guid campaignId)
                continue;

            CustomCampaignProviderSummaryDto For(NotificationChannel channel)
            {
                var row = campaign.SingleOrDefault(x => x.Channel == channel);
                return row is null ? empty : new CustomCampaignProviderSummaryDto(row.Cards,
                    row.Accepted, row.Failed, row.Pending, row.Cancelled, row.Skipped);
            }
            summaries[campaignId] = new CustomCampaignDeliverySummaryDto(
                For(NotificationChannel.AppleWallet), For(NotificationChannel.GoogleWallet),
                reasons.Where(x => x.CampaignId == campaign.Key)
                    .OrderByDescending(x => x.Count).Take(10)
                    .Select(x => new CustomCampaignFailureReasonDto(x.Channel, x.Reason, x.Count)).ToList());
        }
        return summaries;
    }
}
