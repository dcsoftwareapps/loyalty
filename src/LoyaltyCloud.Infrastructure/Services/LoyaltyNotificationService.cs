using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Notifications;
using LoyaltyCloud.Common.Services;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Domain.Repositories;
using LoyaltyCloud.Infrastructure.Persistence;
using LoyaltyCloud.Infrastructure.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LoyaltyCloud.Infrastructure.Services;

internal sealed class LoyaltyNotificationService : ILoyaltyNotificationService
{
    private readonly ILoyaltyNotificationRepository _notifications;
    private readonly ILoyaltyCardRepository _cards;
    private readonly ICustomerRepository _customers;
    private readonly IEnumerable<INotificationChannelProcessor> _processors;
    private readonly IDateTimeProvider _dt;
    private readonly IUnitOfWork _uow;
    private readonly AppDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly ILogger<LoyaltyNotificationService> _logger;
    private readonly bool _allowUnconsentedStagingRecipients;

    public LoyaltyNotificationService(
        ILoyaltyNotificationRepository notifications,
        ILoyaltyCardRepository cards,
        ICustomerRepository customers,
        IEnumerable<INotificationChannelProcessor> processors,
        IDateTimeProvider dt,
        IUnitOfWork uow,
        AppDbContext db,
        ITenantContext tenantContext,
        ILogger<LoyaltyNotificationService> logger,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        _notifications = notifications;
        _cards = cards;
        _customers = customers;
        _processors = processors;
        _dt = dt;
        _uow = uow;
        _db = db;
        _tenantContext = tenantContext;
        _logger = logger;
        _allowUnconsentedStagingRecipients = StagingMarketingConsentPolicy.IsBypassEnabled(configuration, environment);
    }

    public async Task<NotificationDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var notification = await _notifications.GetByIdAsync(id, ct);
        return notification is null ? null : await MapAsync(notification, ct);
    }

    public async Task<IReadOnlyList<NotificationDto>> ListAsync(
        Guid? customerId,
        NotificationType? type,
        NotificationStatus? status,
        NotificationChannel? channel,
        DateTime? fromUtc,
        DateTime? toUtc,
        int take,
        CancellationToken ct = default)
    {
        var rows = await _notifications.ListAsync(customerId, type, status, channel, fromUtc, toUtc, take, ct);
        var list = new List<NotificationDto>();
        foreach (var row in rows)
            list.Add(await MapAsync(row, ct));
        return list.AsReadOnly();
    }

    public async Task<NotificationMetricsDto> GetMetricsAsync(CancellationToken ct = default)
    {
        var tenantId = _tenantContext.RequireTenantId();
        var pending = await _db.LoyaltyNotifications.AsNoTracking().CountAsync(n => n.TenantId == tenantId && n.Status == NotificationStatus.Pending, ct);
        var processed = await _db.LoyaltyNotifications.AsNoTracking().CountAsync(n => n.TenantId == tenantId && (n.Status == NotificationStatus.Delivered || n.Status == NotificationStatus.PartiallyDelivered), ct);
        var failed = await _db.LoyaltyNotifications.AsNoTracking().CountAsync(n => n.TenantId == tenantId && n.Status == NotificationStatus.Failed, ct);
        var customersReached = await _db.LoyaltyNotifications.AsNoTracking()
            .Where(n => n.TenantId == tenantId && (n.Status == NotificationStatus.Delivered || n.Status == NotificationStatus.PartiallyDelivered))
            .Select(n => n.CustomerId)
            .Distinct()
            .CountAsync(ct);
        var pushesAttempted = await (
            from delivery in _db.NotificationDeliveries.AsNoTracking()
            join notification in _db.LoyaltyNotifications.AsNoTracking()
                on new { delivery.TenantId, Id = delivery.LoyaltyNotificationId } equals new { notification.TenantId, notification.Id }
            where delivery.TenantId == tenantId
            select (int?)delivery.PushesAttempted).SumAsync(ct) ?? 0;
        var pushesFailed = await (
            from delivery in _db.NotificationDeliveries.AsNoTracking()
            join notification in _db.LoyaltyNotifications.AsNoTracking()
                on new { delivery.TenantId, Id = delivery.LoyaltyNotificationId } equals new { notification.TenantId, notification.Id }
            where delivery.TenantId == tenantId
            select (int?)delivery.PushesFailed).SumAsync(ct) ?? 0;
        return new NotificationMetricsDto(pending, processed, failed, customersReached, pushesAttempted, pushesFailed);
    }

    public async Task<NotificationDto> CreateAsync(CreateLoyaltyNotificationRequest request, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(request.CorrelationId))
        {
            var existing = await _notifications.GetByCorrelationIdAsync(request.CorrelationId, ct);
            if (existing is not null)
            {
                _logger.LogInformation("Notification duplicate avoided for correlation {CorrelationId}.", request.CorrelationId);
                return await MapAsync(existing, ct);
            }
        }

        var card = await _cards.GetBySerialNumberAsync(request.SerialNumber, ct)
            ?? throw new InvalidOperationException($"No se encontro tarjeta '{request.SerialNumber}'.");
        var customer = await _customers.GetByIdAsync(card.CustomerId, ct)
            ?? throw new InvalidOperationException("No se encontro cliente asociado.");
        if (request.Type == NotificationType.Custom && !_allowUnconsentedStagingRecipients &&
            !await _db.CustomerMarketingConsents.AsNoTracking()
                .AnyAsync(x => x.TenantId == card.TenantId && x.CustomerId == customer.Id && x.IsOptedIn, ct))
            throw new InvalidOperationException("El cliente no autorizó mensajes promocionales.");

        var channels = request.Channels.Count == 0
            ? [NotificationChannel.AppleWallet]
            : request.Channels.Distinct().ToArray();
        var now = _dt.UtcNow;
        var notification = new LoyaltyNotification(
            Guid.NewGuid(),
            card.TenantId,
            customer.Id,
            card.Id,
            request.Type,
            request.Title,
            request.Message,
            now,
            request.ScheduledAtUtc,
            request.DisplayUntilUtc,
            request.CorrelationId,
            request.Source,
            request.MetadataJson,
            request.CustomNotificationCampaignId,
            request.ShortMessage,
            request.LongMessage);

        foreach (var channel in channels)
            notification.AddDelivery(new NotificationDelivery(Guid.NewGuid(), notification.TenantId, notification.Id, channel, now));

        await _notifications.AddAsync(notification, ct);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Notification {NotificationId} created ({Type}).", notification.Id, notification.Type);

        if (request.ProcessImmediately && (!request.ScheduledAtUtc.HasValue || request.ScheduledAtUtc <= now))
            return await ProcessAsync(notification.Id, ct);

        return await MapAsync(notification, ct);
    }

    public async Task<NotificationDto> ProcessAsync(Guid id, CancellationToken ct = default)
    {
        var notification = await _notifications.GetByIdAsync(id, ct)
            ?? throw new InvalidOperationException($"No se encontro notificacion {id}.");

        if (notification.Status == NotificationStatus.Cancelled)
            return await MapAsync(notification, ct);

        if (notification.Type == NotificationType.Custom)
        {
            var exclusion = await GetPromotionalExclusionAsync(notification, ct);
            if (exclusion is not null)
                return await CancelIneligibleAsync(notification, exclusion, ct);
        }

        PrepareRetryableWork(notification);
        notification.MarkProcessing(_dt.UtcNow);
        foreach (var delivery in notification.Deliveries.Where(d => d.Status == NotificationDeliveryStatus.Pending))
        {
            // Consent may be withdrawn while the previous provider call is in flight.
            if (notification.Type == NotificationType.Custom)
            {
                var exclusion = await GetPromotionalExclusionAsync(notification, ct);
                if (exclusion is not null)
                    return await CancelIneligibleAsync(notification, exclusion, ct);
            }
            if (notification.Type == NotificationType.Custom && delivery.Channel == NotificationChannel.GoogleWallet)
            {
                var cutoff = _dt.UtcNow.AddHours(-24);
                var recentlyMessaged = await (
                    from previous in _db.LoyaltyNotifications.AsNoTracking()
                    join sent in _db.NotificationDeliveries.AsNoTracking() on previous.Id equals sent.LoyaltyNotificationId
                    where previous.TenantId == notification.TenantId && previous.LoyaltyCardId == notification.LoyaltyCardId
                        && previous.Id != notification.Id && previous.Type == NotificationType.Custom
                        && sent.Channel == NotificationChannel.GoogleWallet
                        && sent.Status == NotificationDeliveryStatus.Succeeded && sent.CompletedAt >= cutoff
                    select sent.Id).AnyAsync(ct);
                if (recentlyMessaged)
                {
                    delivery.MarkProcessing(_dt.UtcNow);
                    delivery.MarkCompleted(NotificationDeliveryStatus.Failed, _dt.UtcNow,
                        failureReason: "Límite de mensajes promocionales: máximo uno por pase cada 24 horas.");
                    continue;
                }
            }
            var processor = _processors.FirstOrDefault(p => p.Channel == delivery.Channel);
            if (processor is null)
            {
                delivery.MarkProcessing(_dt.UtcNow);
                delivery.MarkCompleted(NotificationDeliveryStatus.Unsupported, _dt.UtcNow, failureReason: "Canal no soportado en Fase 5.1.");
                continue;
            }

            await processor.ProcessAsync(notification, delivery, ct);
        }

        var statuses = notification.Deliveries.Select(d => d.Status).ToList();
        var finalStatus =
            statuses.All(s => s is NotificationDeliveryStatus.Succeeded or NotificationDeliveryStatus.NoRecipients or NotificationDeliveryStatus.Unsupported)
                ? NotificationStatus.Delivered
                : statuses.Any(s => s is NotificationDeliveryStatus.Succeeded or NotificationDeliveryStatus.NoRecipients)
                    ? NotificationStatus.PartiallyDelivered
                    : NotificationStatus.Failed;

        var failure = finalStatus == NotificationStatus.Failed
            ? string.Join(" | ", notification.Deliveries.Select(d => d.FailureReason).Where(x => !string.IsNullOrWhiteSpace(x)))
            : null;
        notification.MarkCompleted(finalStatus, _dt.UtcNow, failure);
        _notifications.Update(notification);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Notification {NotificationId} processed with status {Status}.", notification.Id, notification.Status);
        return await MapAsync(notification, ct);
    }

    private async Task<string?> GetPromotionalExclusionAsync(LoyaltyNotification notification, CancellationToken ct)
    {
        if (notification.DisplayUntilUtc <= _dt.UtcNow) return "Mensaje vencido.";
        if (notification.CustomNotificationCampaignId.HasValue && await _db.CustomNotificationCampaigns.AsNoTracking()
                .AnyAsync(x => x.TenantId == notification.TenantId && x.Id == notification.CustomNotificationCampaignId.Value &&
                    x.Status == CustomNotificationCampaignStatus.Cancelled, ct))
            return "Campaña cancelada.";
        var active = await (from card in _db.LoyaltyCards.AsNoTracking()
            join customer in _db.Customers.AsNoTracking() on card.CustomerId equals customer.Id
            where card.TenantId == notification.TenantId && customer.TenantId == notification.TenantId &&
                card.Id == notification.LoyaltyCardId && customer.Id == notification.CustomerId &&
                card.IsActive && customer.IsActive
            select card.Id).AnyAsync(ct);
        if (!active) return "Cliente o tarjeta inactivos o no elegibles.";
        if (_allowUnconsentedStagingRecipients) return null;
        var consent = await _db.CustomerMarketingConsents.AsNoTracking()
            .Where(x => x.TenantId == notification.TenantId && x.CustomerId == notification.CustomerId)
            .Select(x => (bool?)x.IsOptedIn).SingleOrDefaultAsync(ct);
        return consent switch
        {
            true => null,
            false => "Consentimiento promocional revocado.",
            _ => "Sin consentimiento promocional."
        };
    }

    private async Task<NotificationDto> CancelIneligibleAsync(LoyaltyNotification notification, string reason, CancellationToken ct)
    {
        foreach (var delivery in notification.Deliveries.Where(x => x.Status is
                     NotificationDeliveryStatus.Pending or NotificationDeliveryStatus.Failed or NotificationDeliveryStatus.Processing))
            delivery.Cancel(_dt.UtcNow, reason);
        if (notification.Deliveries.Any(x => x.Status == NotificationDeliveryStatus.Succeeded))
            notification.MarkCompleted(NotificationStatus.PartiallyDelivered, _dt.UtcNow,
                reason);
        else
            notification.Cancel(_dt.UtcNow);
        _notifications.Update(notification);
        await _uow.SaveChangesAsync(ct);
        return await MapAsync(notification, ct);
    }

    public async Task<NotificationDto> RetryAsync(Guid id, CancellationToken ct = default)
    {
        var notification = await _notifications.GetByIdAsync(id, ct)
            ?? throw new InvalidOperationException($"No se encontro notificacion {id}.");

        foreach (var delivery in notification.Deliveries)
            delivery.ResetForRetry();

        notification.MarkPendingForRetry();
        _notifications.Update(notification);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Notification {NotificationId} queued for retry.", id);
        return await ProcessAsync(id, ct);
    }

    public async Task<NotificationDto> CancelAsync(Guid id, CancellationToken ct = default)
    {
        var notification = await _notifications.GetByIdAsync(id, ct)
            ?? throw new InvalidOperationException($"No se encontro notificacion {id}.");

        notification.Cancel(_dt.UtcNow);
        foreach (var delivery in notification.Deliveries.Where(d => d.Status == NotificationDeliveryStatus.Pending))
            delivery.Cancel(_dt.UtcNow);
        _notifications.Update(notification);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Notification {NotificationId} cancelled.", id);
        return await MapAsync(notification, ct);
    }

    public async Task<int> ProcessPendingAsync(int batchSize, int maxAttempts, CancellationToken ct = default)
    {
        var pending = await _notifications.GetPendingDueAsync(_dt.UtcNow, batchSize, maxAttempts, ct);
        foreach (var notification in pending)
        {
            if (await _notifications.TryClaimAsync(notification.Id, _dt.UtcNow, ct))
                await ProcessAsync(notification.Id, ct);
        }
        foreach (var campaignId in pending.Where(x => x.CustomNotificationCampaignId.HasValue)
                     .Select(x => x.CustomNotificationCampaignId!.Value).Distinct())
        {
            var campaign = await _db.CustomNotificationCampaigns.SingleOrDefaultAsync(x => x.Id == campaignId, ct);
            if (campaign?.Status != CustomNotificationCampaignStatus.Processing) continue;
            var campaignNotifications = _db.LoyaltyNotifications.AsNoTracking()
                .Where(x => x.CustomNotificationCampaignId == campaignId);
            var total = await campaignNotifications.CountAsync(ct);
            var unfinished = await campaignNotifications.AnyAsync(x =>
                x.Status == NotificationStatus.Pending || x.Status == NotificationStatus.Processing ||
                ((x.Status == NotificationStatus.Failed || x.Status == NotificationStatus.PartiallyDelivered) && x.Deliveries.Any(d =>
                    d.Status == NotificationDeliveryStatus.Failed && d.AttemptCount < maxAttempts &&
                    d.FailureReason != null &&
                    (d.FailureReason.StartsWith(NotificationDeliveryFailureReasons.TransientApnsFailurePrefix) ||
                     d.FailureReason.StartsWith(NotificationDeliveryFailureReasons.TransientGoogleFailurePrefix)))), ct);
            if (unfinished) continue;
            var succeeded = await campaignNotifications.CountAsync(x => x.Status == NotificationStatus.Delivered ||
                x.Status == NotificationStatus.PartiallyDelivered, ct);
            var failed = total - succeeded;
            campaign.MarkCompleted(_dt.UtcNow, total, succeeded, failed,
                failed == 0 ? null : $"{failed} mensaje(s) no fueron enviados.");
            await _uow.SaveChangesAsync(ct);
        }
        return pending.Count;
    }

    private void PrepareRetryableWork(LoyaltyNotification notification)
    {
        var staleBefore = _dt.UtcNow.AddMinutes(-15);
        var changed = false;

        foreach (var delivery in notification.Deliveries)
        {
            if (delivery.Status == NotificationDeliveryStatus.Failed
                && (delivery.FailureReason?.StartsWith(NotificationDeliveryFailureReasons.TransientApnsFailurePrefix, StringComparison.Ordinal) == true
                    || delivery.FailureReason?.StartsWith(NotificationDeliveryFailureReasons.TransientGoogleFailurePrefix, StringComparison.Ordinal) == true))
            {
                delivery.ResetForRetry();
                changed = true;
            }
            else if (delivery.Status == NotificationDeliveryStatus.Processing)
            {
                delivery.ResetStuckProcessing(staleBefore);
                changed |= delivery.Status == NotificationDeliveryStatus.Pending;
            }
        }

        if (changed)
            notification.MarkPendingForRetry();
    }

    private async Task<NotificationDto> MapAsync(LoyaltyNotification notification, CancellationToken ct)
    {
        var baseInfo = await (
            from card in _db.LoyaltyCards.AsNoTracking()
            join customer in _db.Customers.AsNoTracking() on card.CustomerId equals customer.Id
            where card.TenantId == notification.TenantId
               && customer.TenantId == notification.TenantId
               && card.Id == notification.LoyaltyCardId
            select new { customer.FullName, card.SerialNumber })
            .FirstOrDefaultAsync(ct);

        return new NotificationDto(
            notification.Id,
            notification.CustomerId,
            notification.LoyaltyCardId,
            baseInfo?.FullName,
            baseInfo?.SerialNumber,
            notification.Type,
            notification.Title,
            notification.Message,
            notification.Status,
            notification.CreatedAt,
            notification.ScheduledAtUtc,
            notification.DisplayUntilUtc,
            notification.ProcessedAt,
            notification.CorrelationId,
            notification.Source,
            notification.CustomNotificationCampaignId,
            notification.ShortMessage,
            notification.LongMessage,
            notification.FailureReason,
            notification.Deliveries.Select(d => new NotificationDeliveryDto(
                d.Id,
                d.Channel,
                d.Status,
                d.AttemptCount,
                d.DevicesFound,
                d.PushesAttempted,
                d.PushesAccepted,
                d.PushesFailed,
                d.FailureReason)).ToList());
    }
}
