using LoyaltyCloud.Domain.Enums;

namespace LoyaltyCloud.Application.Notifications.Custom;

public sealed record CustomNotificationCampaignDto(
    Guid Id,
    string Name,
    string Title,
    string ShortMessage,
    string LongMessage,
    string AudienceType,
    int? MinimumPoints,
    int? PointsExpiringDaysAhead,
    DateTime? ScheduledAtUtc,
    DateTime DisplayUntilUtc,
    CustomNotificationCampaignStatus Status,
    DateTime CreatedAt,
    DateTime? StartedAt,
    DateTime? CompletedAt,
    DateTime? CancelledAt,
    int IntendedRecipients,
    int NotificationsCreated,
    int NotificationsSucceeded,
    int NotificationsFailed,
    string? FailureReason,
    TargetedAudienceCriteria? Targeting = null,
    string? CreatedByOperatorId = null,
    CustomCampaignAudienceSummaryDto? AudienceSummary = null,
    CustomCampaignDeliverySummaryDto? DeliverySummary = null);

public sealed record CustomCampaignAudienceSummaryDto(
    int MatchedCustomers,
    int EligibleCustomers,
    int ExcludedInactive,
    int ExcludedNoConsent,
    int ExcludedNoWallet,
    int AppleEligibleCards,
    int GoogleEligibleCards);

public sealed record CustomCampaignProviderSummaryDto(
    int Cards,
    int AcceptedRequests,
    int FailedDeliveries,
    int PendingDeliveries,
    int CancelledDeliveries,
    int NoRecipientsOrUnsupported);

public sealed record CustomCampaignDeliverySummaryDto(
    CustomCampaignProviderSummaryDto Apple,
    CustomCampaignProviderSummaryDto Google,
    IReadOnlyList<CustomCampaignFailureReasonDto> Reasons);

public sealed record CustomCampaignFailureReasonDto(
    NotificationChannel Channel,
    string Reason,
    int Count);

public sealed record CustomNotificationAudiencePreviewDto(
    string AudienceType,
    int TotalRecipients,
    int ExcludedWithoutDeviceRegistration,
    IReadOnlyList<CustomNotificationLevelDistributionDto> LevelDistribution,
    IReadOnlyList<CustomNotificationAudienceRecipientDto> SampleRecipients,
    string Criteria,
    IReadOnlyList<string> Warnings,
    int AppleRecipients = 0,
    int GoogleRecipients = 0,
    int MatchedCustomers = 0,
    int ExcludedInactive = 0,
    string? AudienceHash = null,
    int ExcludedNoConsent = 0,
    bool ConsentBypassedForStaging = false);

public sealed record CustomNotificationAudienceRecipientDto(
    Guid CustomerId,
    Guid LoyaltyCardId,
    string CustomerName,
    string SerialNumber,
    string Level,
    int CurrentPoints,
    int DeviceRegistrationCount,
    int GoogleWalletCount = 0);

public sealed record CustomNotificationLevelDistributionDto(
    string Level,
    int Count);

public sealed record TargetedAudiencePageDto(
    int Page,
    int PageSize,
    int TotalCustomers,
    IReadOnlyList<TargetedAudienceCustomerDto> Customers,
    bool ConsentBypassedForStaging = false);

public sealed record TargetedAudienceCustomerDto(
    Guid CustomerId,
    string CustomerName,
    string SerialNumber,
    string ProgramType,
    int CurrentPoints,
    string Level,
    int? CurrentStamps,
    int? StampsRemaining,
    bool HasAvailableReward,
    bool AppleReachable,
    bool GoogleObjectActive,
    DateTime RegisteredAtUtc,
    bool IsActive,
    bool MarketingOptedIn);

public sealed record CustomNotificationCampaignProcessingDto(
    Guid CampaignId,
    CustomNotificationCampaignStatus Status,
    int IntendedRecipients,
    int NotificationsCreated,
    int NotificationsSucceeded,
    int NotificationsFailed,
    IReadOnlyList<string> Warnings);
