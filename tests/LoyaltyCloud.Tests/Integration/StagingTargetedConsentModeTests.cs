using System.Net;
using System.Net.Http.Json;
using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Application.Notifications.Custom.Commands.CreateCustomNotificationCampaign;
using LoyaltyCloud.Application.Notifications.Custom.Queries.ListCustomNotificationCampaigns;
using LoyaltyCloud.Common.Services;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Infrastructure.Persistence;
using LoyaltyCloud.Infrastructure.Persistence.Seed;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LoyaltyCloud.Tests.Integration;

public sealed class StagingTargetedConsentModeTests
{
    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Public_join_cannot_grant_consent_through_a_crafted_request(string environment)
    {
        using var factory = new CustomWebApplicationFactory(environment, true);
        await factory.EnsureDatabaseCreatedAsync();
        using var response = await factory.CreateClient().PostAsJsonAsync(
            $"api/public/{TenantSeed.KBeautySlug}/join",
            new { firstName = "QA", lastName = "Test", phone = "6465550101",
                marketingConsentOptIn = true });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await InTenantAsync(factory, async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            Assert.Empty(await db.CustomerMarketingConsents.ToListAsync());
            Assert.Empty(await db.CustomerMarketingConsentEvents.ToListAsync());
        });
    }

    [Theory]
    [InlineData("Staging", true, true)]
    [InlineData("Staging", false, false)]
    [InlineData("Production", true, false)]
    [InlineData("Development", true, false)]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Only_explicit_staging_mode_can_target_without_consent(
        string environment, bool flag, bool expectedBypass)
    {
        using var factory = new CustomWebApplicationFactory(environment, flag);
        await factory.EnsureDatabaseCreatedAsync();
        var selected = await SeedGoogleAsync(factory, TenantSeed.KBeautyTenantId, DateTime.UtcNow);
        var unselected = await SeedGoogleAsync(factory, TenantSeed.KBeautyTenantId,
            DateTime.UtcNow.AddMonths(-2));
        var foreign = await SeedGoogleAsync(factory, Guid.NewGuid(), DateTime.UtcNow);
        var criteria = new TargetedAudienceCriteria(CustomerIds: [selected.CustomerId]);

        await InTenantAsync(factory, async sp =>
        {
            var audience = sp.GetRequiredService<ICustomNotificationAudienceReadService>();
            var page = await audience.BrowseTargetedAsync(criteria, 1, 25);
            var preview = await audience.PreviewTargetedAsync(
                CustomNotificationCampaign.AudienceSelectedCustomers, criteria, 25);
            Assert.Equal(expectedBypass, page.ConsentBypassedForStaging);
            Assert.Equal(expectedBypass, preview.ConsentBypassedForStaging);
            Assert.Equal(expectedBypass ? 1 : 0, preview.TotalRecipients);
            Assert.False(Assert.Single(page.Customers).MarketingOptedIn);
            Assert.DoesNotContain(factory.GoogleWallet.Messages, x => x.ObjectId == unselected.ObjectId);

            await Assert.ThrowsAsync<ArgumentException>(() => audience.PreviewTargetedAsync(
                CustomNotificationCampaign.AudienceSelectedCustomers,
                new TargetedAudienceCriteria(CustomerIds: [foreign.CustomerId]), 25));

            if (expectedBypass)
            {
                var created = await sp.GetRequiredService<ISender>().Send(
                    new CreateCustomNotificationCampaignCommand("STG selected", "NOVEDAD", "Solo uno",
                        "Mensaje de prueba", CustomNotificationCampaign.AudienceSelectedCustomers,
                        null, null, null, DateTime.UtcNow.AddDays(1), true, criteria,
                        preview.TotalRecipients, preview.AudienceHash,
                        Guid.NewGuid().ToString("N"), "test-admin"));
                Assert.True(created.IsSuccess, created.Error);
                await sp.GetRequiredService<ILoyaltyNotificationService>().ProcessPendingAsync(50, 3);
                Assert.Contains(factory.GoogleWallet.Messages, x => x.ObjectId == selected.ObjectId);
                Assert.DoesNotContain(factory.GoogleWallet.Messages, x => x.ObjectId == unselected.ObjectId);
                Assert.DoesNotContain(factory.GoogleWallet.Messages, x => x.ObjectId == foreign.ObjectId);
                var cardDb = sp.GetRequiredService<AppDbContext>();
                var selectedCard = await cardDb.LoyaltyCards.Where(x => x.CustomerId == selected.CustomerId)
                    .Select(x => x.Id).SingleAsync();
                var unselectedCard = await cardDb.LoyaltyCards.Where(x => x.CustomerId == unselected.CustomerId)
                    .Select(x => x.Id).SingleAsync();
                var passMessages = sp.GetRequiredService<IWalletNotificationReadService>();
                Assert.Equal("Solo uno", (await passMessages.GetActiveContextAsync(selectedCard)).CustomMessage?.ShortMessage);
                Assert.Null((await passMessages.GetActiveContextAsync(unselectedCard)).CustomMessage);
            }

            var db = sp.GetRequiredService<AppDbContext>();
            Assert.Empty(await db.CustomerMarketingConsents.ToListAsync());
            Assert.Empty(await db.CustomerMarketingConsentEvents.ToListAsync());
        });
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Staging_birthday_filter_uses_tenant_date_when_utc_is_already_tomorrow()
    {
        var utc = new DateTime(2026, 12, 4, 2, 0, 0, DateTimeKind.Utc);
        using var factory = new CustomWebApplicationFactory("Staging", true, new FixedClock(utc));
        await factory.EnsureDatabaseCreatedAsync();
        var today = await SeedGoogleAsync(factory, TenantSeed.KBeautyTenantId, utc.AddDays(-1));
        var tomorrow = await SeedGoogleAsync(factory, TenantSeed.KBeautyTenantId, utc);

        await InTenantAsync(factory, async sp =>
        {
            var audience = sp.GetRequiredService<ICustomNotificationAudienceReadService>();
            var birthday = await audience.PreviewTargetedAsync(
                CustomNotificationCampaign.AudienceFilteredCustomers,
                new TargetedAudienceCriteria(BirthdayPeriod: "Today"), 25);
            Assert.Contains(birthday.SampleRecipients, x => x.CustomerId == today.CustomerId);
            Assert.DoesNotContain(birthday.SampleRecipients, x => x.CustomerId == tomorrow.CustomerId);
        });
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Staging_mass_audience_includes_authorized_test_cards_without_opt_in()
    {
        using var factory = new CustomWebApplicationFactory("Staging", true);
        await factory.EnsureDatabaseCreatedAsync();
        var today = await SeedGoogleAsync(factory, TenantSeed.KBeautyTenantId, new DateTime(2000, 1, 1));
        var other = await SeedGoogleAsync(factory, TenantSeed.KBeautyTenantId, new DateTime(2000, 2, 1));

        await InTenantAsync(factory, async sp =>
        {
            var audience = sp.GetRequiredService<ICustomNotificationAudienceReadService>();
            var massPreview = await audience.PreviewAsync(CustomNotificationCampaign.AudienceAllWalletUsers,
                null, null, 25);
            Assert.True(massPreview.ConsentBypassedForStaging);
            Assert.Contains(massPreview.SampleRecipients, x => x.CustomerId == today.CustomerId);
            Assert.Contains(massPreview.SampleRecipients, x => x.CustomerId == other.CustomerId);
            var created = await sp.GetRequiredService<ISender>().Send(
                new CreateCustomNotificationCampaignCommand("STG mass", "NOVEDAD", "Para todos",
                    "Mensaje de prueba", CustomNotificationCampaign.AudienceAllWalletUsers,
                    null, null, null, DateTime.UtcNow.AddDays(1), true));
            Assert.True(created.IsSuccess, created.Error);
            Assert.Contains(factory.GoogleWallet.Messages, x => x.ObjectId == today.ObjectId);
            Assert.Contains(factory.GoogleWallet.Messages, x => x.ObjectId == other.ObjectId);
            var history = await sp.GetRequiredService<ISender>().Send(new ListCustomNotificationCampaignsQuery(null));
            Assert.True(history.IsSuccess);
            Assert.Contains(history.Value, x => x.Id == created.Value.Id && x.Status == CustomNotificationCampaignStatus.Completed);
            Assert.Empty(await sp.GetRequiredService<AppDbContext>().CustomerMarketingConsents.ToListAsync());
        });
    }

    private sealed class FixedClock(DateTime utcNow) : IDateTimeProvider
    {
        public DateTime UtcNow => utcNow;
        public DateTime Today => utcNow.Date;
    }

    private static async Task<(Guid CustomerId, string ObjectId)> SeedGoogleAsync(
        CustomWebApplicationFactory factory, Guid tenantId, DateTime birthday)
    {
        var id = Guid.NewGuid();
        var serial = $"STG-QA-{id:N}";
        var objectId = $"issuer-test.member_{tenantId:N}_{id:N}";
        using var scope = factory.Services.CreateScope();
        var now = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>().UtcNow;
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>()
            .SetTenant(tenantId, tenantId == TenantSeed.KBeautyTenantId ? TenantSeed.KBeautySlug : "other-test");
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var customer = new Customer(id, tenantId, $"QA {id:N}", $"{id:N}@example.test",
            new DateTime(2000, birthday.Month, birthday.Day), now);
        var card = new LoyaltyCard(Guid.NewGuid(), tenantId, id, serial, now);
        var wallet = new MemberDigitalWallet(Guid.NewGuid(), tenantId, id, card.Id,
            DigitalWalletProvider.Google, "issuer-test.loyalty", objectId, now);
        wallet.MarkSynchronized(now);
        db.Customers.Add(customer);
        db.LoyaltyCards.Add(card);
        db.MemberDigitalWallets.Add(wallet);
        await db.SaveChangesAsync();
        return (id, objectId);
    }

    private static async Task InTenantAsync(CustomWebApplicationFactory factory,
        Func<IServiceProvider, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>()
            .SetTenant(TenantSeed.KBeautyTenantId, TenantSeed.KBeautySlug);
        await action(scope.ServiceProvider);
    }
}
