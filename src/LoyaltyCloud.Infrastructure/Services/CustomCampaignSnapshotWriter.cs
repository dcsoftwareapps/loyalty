using System.Text.Json;
using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LoyaltyCloud.Infrastructure.Services;

internal sealed class CustomCampaignSnapshotWriter(AppDbContext db, ITenantContext tenantContext)
    : ICustomCampaignSnapshotWriter
{
    public async Task CreateAsync(CustomNotificationCampaign campaign,
        IReadOnlyList<CustomNotificationAudienceRecipientDto> recipients, CancellationToken ct)
    {
        var tenantId = tenantContext.RequireTenantId();
        if (campaign.TenantId != tenantId) throw new InvalidOperationException("Campaña de otro negocio.");
        if (recipients.Count == 0 || recipients.Count > 10_000)
            throw new ArgumentException("La campaña requiere entre 1 y 10,000 destinatarios elegibles.");
        if (campaign.Status != CustomNotificationCampaignStatus.Draft &&
            campaign.Status != CustomNotificationCampaignStatus.Scheduled)
            throw new InvalidOperationException("Esta campaña ya fue preparada.");
        if (await db.LoyaltyNotifications.AnyAsync(x => x.CustomNotificationCampaignId == campaign.Id, ct))
            throw new InvalidOperationException("Esta campaña ya tiene una audiencia congelada.");

        var now = DateTime.UtcNow;
        var metadata = JsonSerializer.Serialize(new { campaignId = campaign.Id,
            audienceType = campaign.AudienceType, shortMessage = campaign.ShortMessage,
            longMessage = campaign.LongMessage });
        var notifications = new List<LoyaltyNotification>(recipients.Count);
        foreach (var recipient in recipients.DistinctBy(x => x.LoyaltyCardId))
        {
            if (recipient.DeviceRegistrationCount == 0 && recipient.GoogleWalletCount == 0) continue;
            var notification = new LoyaltyNotification(Guid.NewGuid(), tenantId, recipient.CustomerId,
                recipient.LoyaltyCardId, NotificationType.Custom, campaign.Title, campaign.LongMessage,
                now, campaign.ScheduledAtUtc, campaign.DisplayUntilUtc,
                $"custom-campaign:{campaign.Id:N}:{recipient.SerialNumber}", "custom-campaign", metadata,
                campaign.Id, campaign.ShortMessage, campaign.LongMessage);
            if (recipient.DeviceRegistrationCount > 0)
                notification.AddDelivery(new NotificationDelivery(Guid.NewGuid(), tenantId, notification.Id,
                    NotificationChannel.AppleWallet, now));
            if (recipient.GoogleWalletCount > 0)
                notification.AddDelivery(new NotificationDelivery(Guid.NewGuid(), tenantId, notification.Id,
                    NotificationChannel.GoogleWallet, now));
            notifications.Add(notification);
        }
        if (notifications.Count != recipients.Count)
            throw new InvalidOperationException("La audiencia cambió; vuelve a revisar los destinatarios.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        campaign.MarkProcessing(now, notifications.Count);
        db.LoyaltyNotifications.AddRange(notifications);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
