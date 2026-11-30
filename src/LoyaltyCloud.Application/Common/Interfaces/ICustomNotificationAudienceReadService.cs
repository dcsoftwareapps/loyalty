using LoyaltyCloud.Application.Notifications.Custom;

namespace LoyaltyCloud.Application.Common.Interfaces;

public interface ICustomNotificationAudienceReadService
{
    Task<CustomNotificationAudiencePreviewDto> PreviewAsync(
        string audienceType,
        int? minimumPoints,
        int? pointsExpiringDaysAhead,
        int sampleSize,
        CancellationToken ct = default);

    Task<IReadOnlyList<CustomNotificationAudienceRecipientDto>> ResolveRecipientsAsync(
        string audienceType,
        int? minimumPoints,
        int? pointsExpiringDaysAhead,
        CancellationToken ct = default);

    Task<CustomNotificationAudiencePreviewDto> PreviewTargetedAsync(
        string audienceType,
        TargetedAudienceCriteria criteria,
        int sampleSize,
        CancellationToken ct = default);

    Task<IReadOnlyList<CustomNotificationAudienceRecipientDto>> ResolveTargetedAsync(
        string audienceType,
        TargetedAudienceCriteria criteria,
        CancellationToken ct = default);

    Task<TargetedAudiencePageDto> BrowseTargetedAsync(
        TargetedAudienceCriteria criteria,
        int page,
        int pageSize,
        CancellationToken ct = default);
}
