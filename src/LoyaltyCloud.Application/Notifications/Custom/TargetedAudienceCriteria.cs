using LoyaltyCloud.Domain.Enums;

namespace LoyaltyCloud.Application.Notifications.Custom;

/// <summary>Server-side, AND-combined criteria for one campaign audience.</summary>
public sealed record TargetedAudienceCriteria(
    IReadOnlyList<Guid>? CustomerIds = null,
    string? Search = null,
    string? MemberSerial = null,
    DateTime? RegisteredFromUtc = null,
    DateTime? RegisteredBeforeUtc = null,
    bool? IsActive = null,
    LoyaltyProgramType? ProgramType = null,
    DigitalWalletProvider? WalletProvider = null,
    int? MinimumPoints = null,
    int? MaximumPoints = null,
    string? Level = null,
    int? MinimumStamps = null,
    int? MaximumStamps = null,
    int? StampsRemaining = null,
    bool? HasAvailableReward = null,
    int? InactiveDays = null,
    int? RegisteredWithinDays = null,
    string? BirthdayPeriod = null,
    int? BirthdayStartMonth = null,
    int? BirthdayStartDay = null,
    int? BirthdayEndMonth = null,
    int? BirthdayEndDay = null);
