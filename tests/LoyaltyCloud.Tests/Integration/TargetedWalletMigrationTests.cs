using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Domain.Repositories;
using LoyaltyCloud.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using LoyaltyCloud.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Env = LoyaltyCloud.Tests.Integration.TenantProvisioningTests.ProvisioningTestEnvironment;

namespace LoyaltyCloud.Tests.Integration;

public sealed class TargetedWalletMigrationTests
{
    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Snapshot_is_atomic_with_sql_server_retries_enabled()
    {
        await using var env = await Env.CreateAsync();
        const string slug = "snapshot-sql";
        var provision = await env.ProvisionAsync(slug, "Snapshot test", "owner", "Owner123!");
        Assert.True(provision.IsSuccess, provision.Error);
        var tenantId = provision.Value.TenantId;
        var joined = await env.JoinAsync(tenantId, slug, "Ana", "Test", "6465550151");
        Assert.True(joined.IsSuccess, joined.Error);
        var now = DateTime.UtcNow;
        Task<CustomNotificationCampaign> CreateSnapshot() => env.InTenantScopeAsync(tenantId, slug, async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            Assert.True(db.Database.CreateExecutionStrategy().RetriesOnFailure);
            var card = await db.LoyaltyCards.SingleAsync(x => x.SerialNumber == joined.Value.SerialNumber);
            var proposed = new CustomNotificationCampaign(Guid.NewGuid(), tenantId, "Snapshot", "NOVEDAD",
                "Mensaje", "Detalle", CustomNotificationCampaign.AudienceSelectedCustomers, null, null,
                null, now.AddDays(1), now, "{}", requestId: "sql-snapshot");
            await sp.GetRequiredService<ICustomNotificationCampaignRepository>().AddAsync(proposed);
            return await sp.GetRequiredService<ICustomCampaignSnapshotWriter>().CreateAsync(proposed,
                [new(card.CustomerId, card.Id, "Ana Test", card.SerialNumber, "Base", 0, 1, 1)], default);
        });
        var campaigns = await Task.WhenAll(CreateSnapshot(), CreateSnapshot());
        var campaign = campaigns[0];
        Assert.Equal(campaign.Id, campaigns[1].Id);

        await env.TenantReadAsync(tenantId, slug, async db =>
        {
            var saved = await db.CustomNotificationCampaigns.SingleAsync(x => x.Id == campaign.Id);
            Assert.Equal(CustomNotificationCampaignStatus.Processing, saved.Status);
            var notification = await db.LoyaltyNotifications.Include(x => x.Deliveries)
                .SingleAsync(x => x.CustomNotificationCampaignId == saved.Id);
            Assert.Equal(2, notification.Deliveries.Count);
            return true;
        });
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Sql_claim_is_exclusive_and_reclaims_pending_delivery_after_restart()
    {
        var now = DateTime.UtcNow.AddHours(-1);
        await using var env = await Env.CreateAsync();
        const string slug = "claim-sql";
        var tenant = await env.ProvisionAsync(slug, "Claim test", "owner", "Owner123!");
        Assert.True(tenant.IsSuccess, tenant.Error);
        var tenantId = tenant.Value.TenantId;
        var joined = await env.JoinAsync(tenantId, slug, "Ana", "Test", "6465550152");
        Assert.True(joined.IsSuccess, joined.Error);
        var id = Guid.NewGuid();
        await env.TenantWriteAsync(tenantId, slug, async db =>
        {
            var card = await db.LoyaltyCards.SingleAsync(x => x.SerialNumber == joined.Value.SerialNumber);
            var notification = new LoyaltyNotification(id, tenantId, card.CustomerId, card.Id,
                NotificationType.PointsAdded, "Puntos", "Saldo", now, null, null, null, null, null);
            var completed = new NotificationDelivery(Guid.NewGuid(), tenantId, id, NotificationChannel.AppleWallet, now);
            completed.MarkProcessing(now);
            completed.MarkCompleted(NotificationDeliveryStatus.Succeeded, now, providerReference: "already-accepted");
            notification.AddDelivery(completed);
            notification.AddDelivery(new NotificationDelivery(Guid.NewGuid(), tenantId, id, NotificationChannel.GoogleWallet, now));
            db.LoyaltyNotifications.Add(notification);
            await db.SaveChangesAsync();
        });

        Task<bool> Claim(DateTime at) => env.InTenantScopeAsync(tenantId, slug,
            sp => sp.GetRequiredService<ILoyaltyNotificationRepository>().TryClaimAsync(id, at),
            authenticate: false);
        Assert.Single(await Task.WhenAll(Claim(now), Claim(now)), x => x);

        await env.InTenantScopeAsync(tenantId, slug, async sp =>
        {
            var repo = sp.GetRequiredService<ILoyaltyNotificationRepository>();
            Assert.DoesNotContain(await repo.GetPendingDueAsync(now.AddMinutes(14), 10, 3), x => x.Id == id);
            Assert.Contains(await repo.GetPendingDueAsync(now.AddMinutes(15), 10, 3), x => x.Id == id);
            return true;
        }, authenticate: false);
        Assert.Single(await Task.WhenAll(Claim(now.AddMinutes(15)), Claim(now.AddMinutes(15))), x => x);

        var processed = await env.InTenantScopeAsync(tenantId, slug,
            sp => sp.GetRequiredService<ILoyaltyNotificationService>().ProcessPendingAsync(10, 3),
            authenticate: false);
        Assert.Equal(1, processed);
        await env.TenantReadAsync(tenantId, slug, async db =>
        {
            var saved = await db.LoyaltyNotifications.Include(x => x.Deliveries).SingleAsync(x => x.Id == id);
            Assert.Equal(NotificationStatus.PartiallyDelivered, saved.Status);
            var apple = Assert.Single(saved.Deliveries, x => x.Channel == NotificationChannel.AppleWallet);
            Assert.Equal("already-accepted", apple.ProviderReference);
            Assert.Equal(1, apple.AttemptCount);
            return true;
        });
    }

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
