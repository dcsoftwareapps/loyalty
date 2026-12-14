using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Domain.Entities;

namespace LoyaltyCloud.Application.Common.Interfaces;

/// <summary>Persists the complete recipient snapshot without contacting Wallet providers.</summary>
public interface ICustomCampaignSnapshotWriter
{
    Task<CustomNotificationCampaign> CreateAsync(CustomNotificationCampaign campaign,
        IReadOnlyList<CustomNotificationAudienceRecipientDto> recipients, CancellationToken ct);
}
