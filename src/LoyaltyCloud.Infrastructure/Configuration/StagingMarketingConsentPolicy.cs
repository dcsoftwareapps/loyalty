using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace LoyaltyCloud.Infrastructure.Configuration;

public static class StagingMarketingConsentPolicy
{
    public const string Setting = "TargetedNotifications:AllowUnconsentedRecipientsInStaging";

    public static bool IsBypassEnabled(IConfiguration configuration, IHostEnvironment environment) =>
        environment.IsStaging() && configuration.GetValue<bool>(Setting);
}
