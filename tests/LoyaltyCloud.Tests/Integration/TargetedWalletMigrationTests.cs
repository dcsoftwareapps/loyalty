using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Env = LoyaltyCloud.Tests.Integration.TenantProvisioningTests.ProvisioningTestEnvironment;

namespace LoyaltyCloud.Tests.Integration;

public sealed class TargetedWalletMigrationTests
{
    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Migration_preserves_existing_cards_and_campaigns_without_inventing_consent()
    {
        await using var env = await Env.CreateAsync("20261016220653_AddStampUpcomingRewardImage");
        const string slug = "targeted-migration-local";
        var provision = await env.ProvisionAsync(slug, "Migration test", "owner", "Owner123!",
            programType: LoyaltyProgramType.Points);
        Assert.True(provision.IsSuccess, provision.Error);
        var tenantId = provision.Value.TenantId;
        var joined = await env.JoinAsync(tenantId, slug, "Ana", "Test", "6465550199");
        Assert.True(joined.IsSuccess, joined.Error);
        var campaignId = Guid.NewGuid();
        var before = await env.TenantReadAsync(tenantId, slug, async db =>
        {
            var card = await db.LoyaltyCards.SingleAsync(x => x.SerialNumber == joined.Value.SerialNumber);
            var now = DateTime.UtcNow;
            await db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO CustomNotificationCampaigns
                    (Id, TenantId, Name, Title, ShortMessage, LongMessage, AudienceType,
                     DisplayUntilUtc, Status, CreatedAt, IntendedRecipients, NotificationsCreated,
                     NotificationsSucceeded, NotificationsFailed)
                VALUES ({campaignId}, {tenantId}, {"Historical campaign"}, {"NOVEDAD"},
                    {"Mensaje"}, {"Detalle"}, {"AllWalletUsers"}, {now.AddDays(1)},
                    {"Completed"}, {now}, {0}, {0}, {0}, {0})");
            return (card.Id, card.CurrentPoints);
        });

        await env.PlatformReadAsync(async db => { await db.Database.MigrateAsync(); return true; });
        await env.TenantReadAsync(tenantId, slug, async db =>
        {
            var card = await db.LoyaltyCards.SingleAsync(x => x.Id == before.Id);
            Assert.Equal(before.CurrentPoints, card.CurrentPoints);
            Assert.Equal(joined.Value.CustomerId, card.CustomerId);
            var campaign = await db.CustomNotificationCampaigns.SingleAsync(x => x.Id == campaignId);
            Assert.Equal("Historical campaign", campaign.Name);
            Assert.Null(campaign.TargetingJson);
            Assert.Null(campaign.AudienceSummaryJson);
            Assert.Empty(await db.CustomerMarketingConsents.ToListAsync());
            Assert.Empty(await db.CustomerMarketingConsentEvents.ToListAsync());
            var tenantContext = new TenantContext();
            tenantContext.SetTenant(tenantId, slug);
            var historicalSummary = await new CustomCampaignHistoryReadService(db, tenantContext)
                .GetDeliverySummariesAsync([campaignId]);
            Assert.Empty(historicalSummary);
            return true;
        });
    }
}
