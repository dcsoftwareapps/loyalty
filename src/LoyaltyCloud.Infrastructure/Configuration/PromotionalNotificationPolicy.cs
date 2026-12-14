using LoyaltyCloud.Application.Common.Interfaces;
using Microsoft.Extensions.Hosting;

namespace LoyaltyCloud.Infrastructure.Configuration;

internal sealed class PromotionalNotificationPolicy(IHostEnvironment environment) : IPromotionalNotificationPolicy
{
    public bool TargetedCampaignsDisabled => environment.IsProduction();
}
