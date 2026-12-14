using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Common.Results;
using MediatR;

namespace LoyaltyCloud.Application.Notifications.Custom.Commands.CreateCustomNotificationCampaign;

public sealed record CreateCustomNotificationCampaignCommand(
    string Name,
    string Title,
    string ShortMessage,
    string LongMessage,
    string AudienceType,
    int? MinimumPoints,
    int? PointsExpiringDaysAhead,
    DateTime? ScheduledAtUtc,
    DateTime DisplayUntilUtc,
    bool SendImmediately,
    TargetedAudienceCriteria? Targeting = null,
    int? ExpectedRecipients = null,
    string? ExpectedAudienceHash = null,
    string? RequestId = null,
    string? CreatedByOperatorId = null) : IRequest<Result<CustomNotificationCampaignDto>>;
