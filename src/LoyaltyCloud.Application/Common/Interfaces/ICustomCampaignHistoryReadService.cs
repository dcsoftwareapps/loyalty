using LoyaltyCloud.Application.Notifications.Custom;

namespace LoyaltyCloud.Application.Common.Interfaces;

public interface ICustomCampaignHistoryReadService
{
    Task<IReadOnlyDictionary<Guid, CustomCampaignDeliverySummaryDto>> GetDeliverySummariesAsync(
        IReadOnlyCollection<Guid> campaignIds, CancellationToken ct = default);
}
