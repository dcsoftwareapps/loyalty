using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.API.Controllers;
using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Application.Notifications.Custom.Commands.CreateCustomNotificationCampaign;
using LoyaltyCloud.Application.Notifications.Custom.Commands.CancelCustomNotificationCampaign;
using LoyaltyCloud.Application.Notifications.Custom.Queries.GetCustomNotificationCampaignById;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Infrastructure.Persistence;
using LoyaltyCloud.Infrastructure.Persistence.Seed;
using LoyaltyCloud.Domain.Repositories;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace LoyaltyCloud.Tests.Integration;

public sealed class TargetedWalletNotificationTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Generic_custom_message_requires_consent_and_cannot_be_misclassified_as_operational()
    {
        var selected = await SeedGoogleAsync(false);
        var serial = await WithTenantAsync(async sp => await sp.GetRequiredService<AppDbContext>()
            .LoyaltyCards.Where(x => x.CustomerId == selected.CustomerId).Select(x => x.SerialNumber).SingleAsync());
        CreateLoyaltyNotificationRequest Request() => new(serial, NotificationType.Custom, "NOVEDAD", "Mensaje",
            null, DateTime.UtcNow.AddDays(1), [NotificationChannel.GoogleWallet],
            $"manual:{Guid.NewGuid():N}", "api", null, false, ShortMessage: "Mensaje", LongMessage: "Detalle");
        await Assert.ThrowsAsync<InvalidOperationException>(() => WithTenantAsync(sp =>
            sp.GetRequiredService<ILoyaltyNotificationService>().CreateAsync(Request())));
        await WithTenantAsync(async sp =>
        {
            await sp.GetRequiredService<IMarketingConsentWriter>().RecordAsync(selected.CustomerId, true,
                "test-explicit-opt-in", CancellationToken.None);
            await sp.GetRequiredService<AppDbContext>().SaveChangesAsync();
        });
        var allowed = await WithTenantAsync(sp => sp.GetRequiredService<ILoyaltyNotificationService>().CreateAsync(Request()));
        Assert.Equal(selected.CustomerId, allowed.CustomerId);

        var controller = new NotificationsController(null!);
        var rejected = await controller.Create(new NotificationsController.NotificationRequest(serial, "Aviso", "Mensaje",
            NotificationType.LevelChanged, null, DateTime.UtcNow.AddDays(1), null, null, null, null, null, null),
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(rejected);
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Revocation_during_Apple_delivery_prevents_subsequent_Google_delivery()
    {
        var selected = await SeedGoogleAsync(true);
        var criteria = new TargetedAudienceCriteria(CustomerIds: [selected.CustomerId]);
        await WithTenantAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var serial = await db.LoyaltyCards.Where(x => x.CustomerId == selected.CustomerId)
                .Select(x => x.SerialNumber).SingleAsync();
            db.DeviceRegistrations.Add(new DeviceRegistration(Guid.NewGuid(), TenantSeed.KBeautyTenantId,
                $"device-{selected.CustomerId:N}", "pass.test.loyalty", serial,
                $"push-{selected.CustomerId:N}", DateTime.UtcNow));
            await db.SaveChangesAsync();
        });
        var preview = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .PreviewTargetedAsync(CustomNotificationCampaign.AudienceSelectedCustomers, criteria, 25));
        var created = await WithTenantAsync(sp => sp.GetRequiredService<ISender>().Send(
            new CreateCustomNotificationCampaignCommand("Mid-send withdrawal", "NOVEDAD", "Mensaje", "Detalle",
                CustomNotificationCampaign.AudienceSelectedCustomers, null, null, null,
                DateTime.UtcNow.AddDays(2), true, criteria, preview.TotalRecipients,
                preview.AudienceHash, Guid.NewGuid().ToString("N"), "admin")));
        Assert.True(created.IsSuccess, created.Error);
        Factory.Apn.OnSendAsync = async () => await WithTenantAsync(async sp =>
        {
            await sp.GetRequiredService<IMarketingConsentWriter>().RecordAsync(selected.CustomerId, false,
                "test-mid-send-withdrawal", CancellationToken.None);
            await sp.GetRequiredService<AppDbContext>().SaveChangesAsync();
        });
        try
        {
            await WithTenantAsync(sp => sp.GetRequiredService<ILoyaltyNotificationService>()
                .ProcessPendingAsync(100, 3));
        }
        finally { Factory.Apn.OnSendAsync = null; }
        Assert.DoesNotContain(Factory.GoogleWallet.Messages, x => x.ObjectId == selected.ObjectId);
        await WithTenantAsync(async sp =>
        {
            var notification = await sp.GetRequiredService<AppDbContext>().LoyaltyNotifications
                .Include(x => x.Deliveries).SingleAsync(x => x.CustomNotificationCampaignId == created.Value.Id);
            Assert.Contains(notification.Deliveries, x => x.Channel == NotificationChannel.GoogleWallet &&
                x.Status == NotificationDeliveryStatus.Cancelled);
            var history = await sp.GetRequiredService<ISender>()
                .Send(new GetCustomNotificationCampaignByIdQuery(created.Value.Id));
            Assert.True(history.IsSuccess, history.Error);
            Assert.Equal(1, history.Value.DeliverySummary?.Google.CancelledDeliveries);
            Assert.Contains(history.Value.DeliverySummary!.Reasons,
                x => x.Channel == NotificationChannel.GoogleWallet && x.Reason.Contains("revocado"));
        });
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Targeted_campaign_cannot_be_scheduled()
    {
        var selected = await SeedGoogleAsync(true);
        var criteria = new TargetedAudienceCriteria(CustomerIds: [selected.CustomerId]);
        var preview = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .PreviewTargetedAsync(CustomNotificationCampaign.AudienceSelectedCustomers, criteria, 25));
        var result = await WithTenantAsync(sp => sp.GetRequiredService<ISender>().Send(
            new CreateCustomNotificationCampaignCommand("Scheduled target", "NOVEDAD", "Un mensaje", "Detalle",
                CustomNotificationCampaign.AudienceSelectedCustomers, null, null, DateTime.UtcNow.AddHours(1),
                DateTime.UtcNow.AddDays(2), false, criteria, preview.TotalRecipients,
                preview.AudienceHash, Guid.NewGuid().ToString("N"), "admin")));
        Assert.True(result.IsFailure);
        await WithTenantAsync(async sp => Assert.False(await sp.GetRequiredService<AppDbContext>()
            .CustomNotificationCampaigns.AnyAsync(x => x.Name == "Scheduled target")));
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Selected_recipient_is_frozen_and_opt_out_prevents_delivery()
    {
        var selected = await SeedGoogleAsync(true);
        var other = await SeedGoogleAsync(true);
        var criteria = new TargetedAudienceCriteria(CustomerIds: [selected.CustomerId]);
        var preview = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .PreviewTargetedAsync(CustomNotificationCampaign.AudienceSelectedCustomers, criteria, 25));
        Assert.Equal(1, preview.TotalRecipients);
        Assert.NotNull(preview.AudienceHash);

        var command = new CreateCustomNotificationCampaignCommand("Selected campaign", "NOVEDAD",
            "Un mensaje", "Mensaje dirigido", CustomNotificationCampaign.AudienceSelectedCustomers,
            null, null, null, DateTime.UtcNow.AddDays(2), true, criteria,
            preview.TotalRecipients, preview.AudienceHash, Guid.NewGuid().ToString("N"), "admin");
        var created = await WithTenantAsync(sp => sp.GetRequiredService<ISender>().Send(command));
        Assert.True(created.IsSuccess, created.Error);
        var duplicate = await WithTenantAsync(sp => sp.GetRequiredService<ISender>().Send(command));
        Assert.True(duplicate.IsSuccess, duplicate.Error);
        Assert.Equal(created.Value.Id, duplicate.Value.Id);

        var notificationId = await WithTenantAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var notifications = await db.LoyaltyNotifications
                .Where(x => x.CustomNotificationCampaignId == created.Value.Id).ToListAsync();
            var only = Assert.Single(notifications);
            Assert.Equal(selected.CustomerId, only.CustomerId);
            Assert.NotEqual(other.CustomerId, only.CustomerId);
            return only.Id;
        });

        await WithTenantAsync(async sp =>
        {
            await sp.GetRequiredService<IMarketingConsentWriter>()
                .RecordAsync(selected.CustomerId, false, "verified-withdrawal-test", CancellationToken.None);
            await sp.GetRequiredService<AppDbContext>().SaveChangesAsync();
        });
        await WithTenantAsync(sp => sp.GetRequiredService<ILoyaltyNotificationService>().ProcessAsync(notificationId));
        Assert.DoesNotContain(Factory.GoogleWallet.Messages, x => x.ObjectId == selected.ObjectId);
        await WithTenantAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            Assert.Equal(NotificationStatus.Cancelled, (await db.LoyaltyNotifications.SingleAsync(x => x.Id == notificationId)).Status);
            Assert.Equal(2, await db.CustomerMarketingConsentEvents.CountAsync(x => x.CustomerId == selected.CustomerId));
        });
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Missing_consent_and_other_tenant_ids_cannot_be_targeted()
    {
        var noConsent = await SeedGoogleAsync(false);
        var criteria = new TargetedAudienceCriteria(CustomerIds: [noConsent.CustomerId]);
        var preview = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .PreviewTargetedAsync(CustomNotificationCampaign.AudienceSelectedCustomers, criteria, 25));
        Assert.Equal(1, preview.MatchedCustomers);
        Assert.Equal(0, preview.TotalRecipients);

        var foreignTenantId = Guid.NewGuid();
        var foreignCustomerId = Guid.NewGuid();
        using (var scope = Factory.Services.CreateScope())
        {
            var slug = $"target-foreign-{foreignTenantId:N}";
            scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(foreignTenantId, slug);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTime.UtcNow;
            db.AddRange(new Tenant(foreignTenantId, slug, slug, "America/Tijuana", now),
                new Customer(foreignCustomerId, foreignTenantId, "Foreign Customer", "foreign@example.test",
                    Customer.BirthdayNotCaptured, now),
                new LoyaltyCard(Guid.NewGuid(), foreignTenantId, foreignCustomerId,
                    $"FOREIGN-{foreignCustomerId:N}", now));
            await db.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<ArgumentException>(() => WithTenantAsync(sp =>
            sp.GetRequiredService<ICustomNotificationAudienceReadService>().ResolveTargetedAsync(
                CustomNotificationCampaign.AudienceSelectedCustomers,
                new TargetedAudienceCriteria(CustomerIds: [foreignCustomerId]))));
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Filtered_audience_uses_tenant_local_birthday_and_consent()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Tijuana");
        var localToday = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        var birthday = new DateTime(2000, localToday.Month, localToday.Day);
        var yes = await SeedGoogleAsync(true, birthday);
        await SeedGoogleAsync(false, birthday);
        var criteria = new TargetedAudienceCriteria(BirthdayPeriod: "Today", WalletProvider: DigitalWalletProvider.Google);
        var preview = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .PreviewTargetedAsync(CustomNotificationCampaign.AudienceFilteredCustomers, criteria, 25));
        Assert.Contains(preview.SampleRecipients, x => x.CustomerId == yes.CustomerId);
        Assert.True(preview.MatchedCustomers >= 2);
        Assert.True(preview.ExcludedNoConsent >= 1);
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Birthday_and_points_filters_are_combined_without_inventing_missing_birthdays()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Tijuana");
        var localToday = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        var birthday = new DateTime(1996, localToday.Month, localToday.Day);
        var selected = await SeedGoogleAsync(true, birthday);
        var noBirthday = await SeedGoogleAsync(true);
        var audience = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .ResolveTargetedAsync(CustomNotificationCampaign.AudienceFilteredCustomers,
                new TargetedAudienceCriteria(BirthdayPeriod: "Today", MaximumPoints: 0)));
        Assert.Contains(audience, x => x.CustomerId == selected.CustomerId);
        Assert.DoesNotContain(audience, x => x.CustomerId == noBirthday.CustomerId);
        var none = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .ResolveTargetedAsync(CustomNotificationCampaign.AudienceFilteredCustomers,
                new TargetedAudienceCriteria(Search: selected.CustomerId.ToString(),
                    BirthdayPeriod: "Today", MinimumPoints: 1)));
        Assert.Empty(none);
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Selection_persists_across_pages_and_filter_never_expands_to_everyone()
    {
        var first = await SeedGoogleAsync(true);
        var second = await SeedGoogleAsync(true);
        var third = await SeedGoogleAsync(true);
        var reader = new TargetedAudienceCriteria(WalletProvider: DigitalWalletProvider.Google);
        var page1 = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .BrowseTargetedAsync(reader, 1, 1));
        var page2 = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .BrowseTargetedAsync(reader, 2, 1));
        Assert.NotEqual(page1.Customers[0].CustomerId, page2.Customers[0].CustomerId);
        var selected = new TargetedAudienceCriteria(CustomerIds: [first.CustomerId, second.CustomerId]);
        var recipients = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .ResolveTargetedAsync(CustomNotificationCampaign.AudienceSelectedCustomers, selected));
        Assert.Equal(2, recipients.Count);
        Assert.DoesNotContain(recipients, x => x.CustomerId == third.CustomerId);
        await Assert.ThrowsAsync<ArgumentException>(() => WithTenantAsync(sp =>
            sp.GetRequiredService<ICustomNotificationAudienceReadService>().ResolveTargetedAsync(
                CustomNotificationCampaign.AudienceSelectedCustomers,
                new TargetedAudienceCriteria(CustomerIds: []))));
        await Assert.ThrowsAsync<ArgumentException>(() => WithTenantAsync(sp =>
            sp.GetRequiredService<ICustomNotificationAudienceReadService>().ResolveTargetedAsync(
                CustomNotificationCampaign.AudienceSelectedCustomers,
                new TargetedAudienceCriteria(CustomerIds: [first.CustomerId, first.CustomerId]))));
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Cancelled_targeted_campaign_does_not_send_its_frozen_delivery()
    {
        var selected = await SeedGoogleAsync(true);
        var criteria = new TargetedAudienceCriteria(CustomerIds: [selected.CustomerId]);
        var preview = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .PreviewTargetedAsync(CustomNotificationCampaign.AudienceSelectedCustomers, criteria, 25));
        var created = await WithTenantAsync(sp => sp.GetRequiredService<ISender>().Send(
            new CreateCustomNotificationCampaignCommand("Cancel test", "NOVEDAD", "Un mensaje", "Mensaje dirigido",
                CustomNotificationCampaign.AudienceSelectedCustomers, null, null, null,
                DateTime.UtcNow.AddDays(2), true, criteria, preview.TotalRecipients,
                preview.AudienceHash, Guid.NewGuid().ToString("N"), "admin")));
        Assert.True(created.IsSuccess, created.Error);
        var cancelled = await WithTenantAsync(sp => sp.GetRequiredService<ISender>()
            .Send(new CancelCustomNotificationCampaignCommand(created.Value.Id)));
        Assert.True(cancelled.IsSuccess, cancelled.Error);
        var notificationId = await WithTenantAsync(async sp => await sp.GetRequiredService<AppDbContext>()
            .LoyaltyNotifications.Where(x => x.CustomNotificationCampaignId == created.Value.Id)
            .Select(x => x.Id).SingleAsync());
        await WithTenantAsync(sp => sp.GetRequiredService<ILoyaltyNotificationService>().ProcessAsync(notificationId));
        Assert.DoesNotContain(Factory.GoogleWallet.Messages, x => x.ObjectId == selected.ObjectId);
        await WithTenantAsync(async sp => Assert.Equal(NotificationStatus.Cancelled,
            (await sp.GetRequiredService<AppDbContext>().LoyaltyNotifications.SingleAsync(x => x.Id == notificationId)).Status));
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Apple_pass_reads_processing_message_only_for_selected_card()
    {
        var selected = await SeedGoogleAsync(true);
        var other = await SeedGoogleAsync(true);
        await WithTenantAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var serial = await db.LoyaltyCards.Where(x => x.CustomerId == selected.CustomerId)
                .Select(x => x.SerialNumber).SingleAsync();
            db.DeviceRegistrations.Add(new DeviceRegistration(Guid.NewGuid(), TenantSeed.KBeautyTenantId,
                $"device-{selected.CustomerId:N}", "pass.test.loyalty", serial,
                $"push-{selected.CustomerId:N}", DateTime.UtcNow));
            await db.SaveChangesAsync();
        });
        var criteria = new TargetedAudienceCriteria(CustomerIds: [selected.CustomerId]);
        var preview = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .PreviewTargetedAsync(CustomNotificationCampaign.AudienceSelectedCustomers, criteria, 25));
        var created = await WithTenantAsync(sp => sp.GetRequiredService<ISender>().Send(
            new CreateCustomNotificationCampaignCommand("Apple selected", "NOVEDAD", "Solo para ti", "Detalle privado",
                CustomNotificationCampaign.AudienceSelectedCustomers, null, null, null,
                DateTime.UtcNow.AddDays(2), true, criteria, preview.TotalRecipients,
                preview.AudienceHash, Guid.NewGuid().ToString("N"), "admin")));
        Assert.True(created.IsSuccess, created.Error);
        await WithTenantAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var notification = await db.LoyaltyNotifications.SingleAsync(x => x.CustomNotificationCampaignId == created.Value.Id);
            notification.MarkProcessing(DateTime.UtcNow);
            await db.SaveChangesAsync();
        });
        await WithTenantAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var selectedCard = await db.LoyaltyCards.Where(x => x.CustomerId == selected.CustomerId).Select(x => x.Id).SingleAsync();
            var otherCard = await db.LoyaltyCards.Where(x => x.CustomerId == other.CustomerId).Select(x => x.Id).SingleAsync();
            var reader = sp.GetRequiredService<IWalletNotificationReadService>();
            Assert.Equal("Solo para ti", (await reader.GetActiveContextAsync(selectedCard)).CustomMessage?.ShortMessage);
            Assert.Null((await reader.GetActiveContextAsync(otherCard)).CustomMessage);
            await sp.GetRequiredService<IMarketingConsentWriter>().RecordAsync(selected.CustomerId,
                false, "withdrawal-test", CancellationToken.None);
            await db.SaveChangesAsync();
            Assert.Null((await reader.GetActiveContextAsync(selectedCard)).CustomMessage);
        });
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Worker_processes_frozen_targeted_audience_and_completes_campaign()
    {
        var selected = await SeedGoogleAsync(true);
        var criteria = new TargetedAudienceCriteria(CustomerIds: [selected.CustomerId]);
        var preview = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .PreviewTargetedAsync(CustomNotificationCampaign.AudienceSelectedCustomers, criteria, 25));
        var created = await WithTenantAsync(sp => sp.GetRequiredService<ISender>().Send(
            new CreateCustomNotificationCampaignCommand("Worker target", "NOVEDAD", "Solo para ti", "Detalle privado",
                CustomNotificationCampaign.AudienceSelectedCustomers, null, null, null,
                DateTime.UtcNow.AddDays(2), true, criteria, preview.TotalRecipients,
                preview.AudienceHash, Guid.NewGuid().ToString("N"), "admin")));
        Assert.True(created.IsSuccess, created.Error);

        await WithTenantAsync(sp => sp.GetRequiredService<ILoyaltyNotificationService>()
            .ProcessPendingAsync(100, 3));

        Assert.Contains(Factory.GoogleWallet.Messages, x => x.ObjectId == selected.ObjectId);
        await WithTenantAsync(async sp =>
        {
            var campaign = await sp.GetRequiredService<AppDbContext>().CustomNotificationCampaigns
                .SingleAsync(x => x.Id == created.Value.Id);
            Assert.Equal(CustomNotificationCampaignStatus.Completed, campaign.Status);
            Assert.Equal(1, campaign.NotificationsSucceeded);
            var directSummary = await sp.GetRequiredService<ICustomCampaignHistoryReadService>()
                .GetDeliverySummariesAsync([campaign.Id]);
            Assert.True(directSummary.ContainsKey(campaign.Id));
            var history = await sp.GetRequiredService<ISender>()
                .Send(new GetCustomNotificationCampaignByIdQuery(campaign.Id));
            Assert.True(history.IsSuccess, history.Error);
            Assert.Equal(1, history.Value.AudienceSummary?.MatchedCustomers);
            Assert.Equal(1, history.Value.AudienceSummary?.EligibleCustomers);
            Assert.Equal(1, history.Value.AudienceSummary?.GoogleEligibleCards);
            Assert.Equal(1, history.Value.DeliverySummary?.Google.AcceptedRequests);
            Assert.Equal(0, history.Value.DeliverySummary?.Apple.Cards);
        });
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Google_card_is_limited_to_one_promotional_message_per_day()
    {
        var selected = await SeedGoogleAsync(true);
        var criteria = new TargetedAudienceCriteria(CustomerIds: [selected.CustomerId]);
        var preview = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .PreviewTargetedAsync(CustomNotificationCampaign.AudienceSelectedCustomers, criteria, 25));
        foreach (var title in new[] { "First", "Second" })
        {
            var created = await WithTenantAsync(sp => sp.GetRequiredService<ISender>().Send(
                new CreateCustomNotificationCampaignCommand(title, "NOVEDAD", title, title,
                    CustomNotificationCampaign.AudienceSelectedCustomers, null, null, null,
                    DateTime.UtcNow.AddDays(2), true, criteria, preview.TotalRecipients,
                    preview.AudienceHash, Guid.NewGuid().ToString("N"), "admin")));
            Assert.True(created.IsSuccess, created.Error);
            await WithTenantAsync(sp => sp.GetRequiredService<ILoyaltyNotificationService>()
                .ProcessPendingAsync(100, 3));
        }
        Assert.Single(Factory.GoogleWallet.Messages, x => x.ObjectId == selected.ObjectId);
        await WithTenantAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var deliveries = await (from delivery in db.NotificationDeliveries
                join notification in db.LoyaltyNotifications on delivery.LoyaltyNotificationId equals notification.Id
                where notification.CustomerId == selected.CustomerId && notification.Type == NotificationType.Custom
                    && delivery.Channel == NotificationChannel.GoogleWallet
                select delivery).ToListAsync();
            Assert.Contains(deliveries, x => x.Status == NotificationDeliveryStatus.Succeeded);
            Assert.Contains(deliveries, x => x.Status == NotificationDeliveryStatus.Failed &&
                x.FailureReason!.Contains("24 horas"));
        });
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Google_429_respects_retry_after_and_does_not_mark_success()
    {
        var selected = await SeedGoogleAsync(true);
        var criteria = new TargetedAudienceCriteria(CustomerIds: [selected.CustomerId]);
        var preview = await WithTenantAsync(sp => sp.GetRequiredService<ICustomNotificationAudienceReadService>()
            .PreviewTargetedAsync(CustomNotificationCampaign.AudienceSelectedCustomers, criteria, 25));
        var created = await WithTenantAsync(sp => sp.GetRequiredService<ISender>().Send(
            new CreateCustomNotificationCampaignCommand("429 target", "NOVEDAD", "Un mensaje", "Detalle",
                CustomNotificationCampaign.AudienceSelectedCustomers, null, null, null,
                DateTime.UtcNow.AddDays(2), true, criteria, preview.TotalRecipients,
                preview.AudienceHash, Guid.NewGuid().ToString("N"), "admin")));
        Assert.True(created.IsSuccess, created.Error);
        var retryAfter = DateTime.UtcNow.AddMinutes(3);
        Factory.GoogleWallet.TransientFailingObjectId = selected.ObjectId;
        Factory.GoogleWallet.TransientRetryAfterUtc = retryAfter;
        try
        {
            await WithTenantAsync(sp => sp.GetRequiredService<ILoyaltyNotificationService>()
                .ProcessPendingAsync(100, 3));
            await WithTenantAsync(async sp =>
            {
                var db = sp.GetRequiredService<AppDbContext>();
                var notification = await db.LoyaltyNotifications.Include(x => x.Deliveries)
                    .SingleAsync(x => x.CustomNotificationCampaignId == created.Value.Id);
                Assert.Equal(NotificationStatus.Failed, notification.Status);
                var delivery = Assert.Single(notification.Deliveries);
                Assert.Equal(NotificationDeliveryStatus.Failed, delivery.Status);
                Assert.Equal(retryAfter, delivery.RetryAfterUtc);
                var repository = sp.GetRequiredService<ILoyaltyNotificationRepository>();
                Assert.DoesNotContain(await repository.GetPendingDueAsync(retryAfter.AddMinutes(-1), 100, 3),
                    x => x.Id == notification.Id);
                Assert.Contains(await repository.GetPendingDueAsync(retryAfter.AddMinutes(1), 100, 3),
                    x => x.Id == notification.Id);
            });
            Assert.DoesNotContain(Factory.GoogleWallet.Messages, x => x.ObjectId == selected.ObjectId);
        }
        finally
        {
            Factory.GoogleWallet.TransientFailingObjectId = null;
            Factory.GoogleWallet.TransientRetryAfterUtc = null;
        }
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Partial_success_with_transient_failure_remains_retryable()
    {
        var selected = await SeedGoogleAsync(true);
        var now = DateTime.UtcNow;
        var notificationId = Guid.NewGuid();
        await WithTenantAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var cardId = await db.LoyaltyCards.Where(x => x.CustomerId == selected.CustomerId).Select(x => x.Id).SingleAsync();
            var notification = new LoyaltyNotification(notificationId, TenantSeed.KBeautyTenantId,
                selected.CustomerId, cardId, NotificationType.Custom, "Test", "Message", now.AddHours(-2),
                null, now.AddDays(1), $"retry-test:{notificationId:N}", "test", null);
            var apple = new NotificationDelivery(Guid.NewGuid(), TenantSeed.KBeautyTenantId,
                notificationId, NotificationChannel.AppleWallet, now.AddHours(-2));
            apple.MarkProcessing(now.AddHours(-2));
            apple.MarkCompleted(NotificationDeliveryStatus.Succeeded, now.AddHours(-2));
            var google = new NotificationDelivery(Guid.NewGuid(), TenantSeed.KBeautyTenantId,
                notificationId, NotificationChannel.GoogleWallet, now.AddHours(-2));
            google.MarkProcessing(now.AddHours(-2));
            google.MarkCompleted(NotificationDeliveryStatus.Failed, now.AddHours(-2),
                failureReason: NotificationDeliveryFailureReasons.TransientGoogleFailurePrefix);
            notification.AddDelivery(apple);
            notification.AddDelivery(google);
            notification.MarkCompleted(NotificationStatus.PartiallyDelivered, now.AddHours(-2));
            db.LoyaltyNotifications.Add(notification);
            await db.SaveChangesAsync();
        });
        await WithTenantAsync(async sp =>
        {
            var repository = sp.GetRequiredService<ILoyaltyNotificationRepository>();
            Assert.Contains(await repository.GetPendingDueAsync(now, 10, 3), x => x.Id == notificationId);
            Assert.True(await repository.TryClaimAsync(notificationId, now));
        });
    }

    [Fact]
    [Trait("Category", "TargetedWalletNotifications")]
    public async Task Stamps_filter_uses_current_cycle_and_rejects_points_criteria()
    {
        var tenantId = Guid.NewGuid();
        var slug = $"target-stamps-{tenantId:N}";
        var customerId = Guid.NewGuid();
        using var scope = Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId, slug);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        var operatorId = Guid.NewGuid();
        var customer = new Customer(customerId, tenantId, "Stamp Customer", "stamp@example.test",
            Customer.BirthdayNotCaptured, now);
        var card = new LoyaltyCard(Guid.NewGuid(), tenantId, customerId, $"STAMP-{tenantId:N}", now);
        var version = new StampProgramVersion(Guid.NewGuid(), tenantId, 1, 3, 0,
            StampReversalPolicy.None, operatorId, now);
        var oldCycle = new StampCycle(Guid.NewGuid(), card, version, now.AddDays(-10));
        oldCycle.Earn(version, now.AddDays(-9));
        oldCycle.Earn(version, now.AddDays(-8));
        oldCycle.Earn(version, now.AddDays(-7));
        var currentCycle = new StampCycle(Guid.NewGuid(), card, version, now.AddDays(-2), sequence: 2);
        currentCycle.Earn(version, now.AddDays(-1));
        currentCycle.Earn(version, now);
        var wallet = new MemberDigitalWallet(Guid.NewGuid(), tenantId, customerId, card.Id,
            DigitalWalletProvider.Google, "issuer-test.loyalty", $"issuer-test.stamp_{customerId:N}", now);
        wallet.MarkSynchronized(now);
        db.AddRange(new Tenant(tenantId, slug, slug, "America/Tijuana", now,
                programType: LoyaltyProgramType.Stamps),
            new TenantAdminUser(operatorId, tenantId, "owner", "test-only-hash", now),
            customer, card, version, oldCycle, currentCycle, wallet,
            new CustomerMarketingConsent(Guid.NewGuid(), tenantId, customerId, true,
                now, "test-explicit-opt-in", "wallet-promotions-v1"));
        await db.SaveChangesAsync();

        var audience = scope.ServiceProvider.GetRequiredService<ICustomNotificationAudienceReadService>();
        var result = await audience.ResolveTargetedAsync(CustomNotificationCampaign.AudienceFilteredCustomers,
            new TargetedAudienceCriteria(MinimumStamps: 2, StampsRemaining: 1));
        Assert.Contains(result, x => x.CustomerId == customerId);
        await Assert.ThrowsAsync<ArgumentException>(() => audience.ResolveTargetedAsync(
            CustomNotificationCampaign.AudienceFilteredCustomers,
            new TargetedAudienceCriteria(MinimumPoints: 10)));
    }

    private async Task<(Guid CustomerId, string ObjectId)> SeedGoogleAsync(bool optedIn, DateTime? birthday = null)
    {
        var id = Guid.NewGuid();
        var serial = $"TARGET-{id:N}";
        var objectId = $"issuer-test.member_{TenantSeed.KBeautyTenantId:N}_{id:N}";
        await WithTenantAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var now = DateTime.UtcNow;
            var customer = new Customer(id, TenantSeed.KBeautyTenantId, $"Selected {id:N}",
                $"{id:N}@example.test", birthday ?? Customer.BirthdayNotCaptured, now);
            var card = new LoyaltyCard(Guid.NewGuid(), TenantSeed.KBeautyTenantId, id, serial, now);
            var wallet = new MemberDigitalWallet(Guid.NewGuid(), TenantSeed.KBeautyTenantId, id,
                card.Id, DigitalWalletProvider.Google, "issuer-test.loyalty", objectId, now);
            wallet.MarkSynchronized(now);
            db.Customers.Add(customer);
            db.LoyaltyCards.Add(card);
            db.MemberDigitalWallets.Add(wallet);
            if (optedIn)
                await sp.GetRequiredService<IMarketingConsentWriter>().RecordAsync(id, true, "test-opt-in", CancellationToken.None);
            await db.SaveChangesAsync();
        });
        return (id, objectId);
    }

    private async Task<T> WithTenantAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        using var scope = Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>()
            .SetTenant(TenantSeed.KBeautyTenantId, TenantSeed.KBeautySlug);
        return await action(scope.ServiceProvider);
    }

    private async Task WithTenantAsync(Func<IServiceProvider, Task> action)
    {
        using var scope = Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>()
            .SetTenant(TenantSeed.KBeautyTenantId, TenantSeed.KBeautySlug);
        await action(scope.ServiceProvider);
    }
}
