using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Domain.ValueObjects;
using LoyaltyCloud.Infrastructure.Persistence;
using LoyaltyCloud.Infrastructure.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using System.Globalization;
using System.Text.Json;

namespace LoyaltyCloud.Infrastructure.Services;

internal sealed class WalletNotificationReadService : IWalletNotificationReadService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantLoyaltyLevelReadService _tenantLevels;
    private readonly ILogger<WalletNotificationReadService> _logger;
    private readonly bool _allowUnconsentedStagingRecipients;
    private readonly bool _targetedDisabled;
    private static readonly CultureInfo SpanishMexico = CultureInfo.GetCultureInfo("es-MX");

    public WalletNotificationReadService(
        AppDbContext db,
        IConfiguration configuration,
        IPromotionalNotificationPolicy promotions,
        ITenantContext tenantContext,
        ITenantLoyaltyLevelReadService tenantLevels,
        ILogger<WalletNotificationReadService> logger,
        IHostEnvironment environment)
    {
        _db = db;
        _configuration = configuration;
        _tenantContext = tenantContext;
        _tenantLevels = tenantLevels;
        _logger = logger;
        _targetedDisabled = promotions.TargetedCampaignsDisabled;
        _allowUnconsentedStagingRecipients = StagingMarketingConsentPolicy.IsBypassEnabled(configuration, environment);
    }

    public async Task<WalletNotificationMessage?> GetActiveMessageAsync(Guid loyaltyCardId, CancellationToken ct = default)
    {
        var context = await GetActiveContextAsync(loyaltyCardId, ct);
        return context.News;
    }

    public async Task<WalletNotificationContext> GetActiveContextAsync(Guid loyaltyCardId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var tenantId = _tenantContext.RequireTenantId();
        var rows = await _db.LoyaltyNotifications
            .AsNoTracking()
            .Where(n => n.TenantId == tenantId
                     && n.LoyaltyCardId == loyaltyCardId
                     && (n.Type != NotificationType.Custom || (_targetedDisabled
                         ? !_db.CustomNotificationCampaigns.Any(c => c.TenantId == tenantId
                             && c.Id == n.CustomNotificationCampaignId
                             && (c.AudienceType == CustomNotificationCampaign.AudienceSelectedCustomers
                                 || c.AudienceType == CustomNotificationCampaign.AudienceFilteredCustomers))
                           && !_db.CustomerMarketingConsents.Any(consent => consent.TenantId == tenantId
                               && consent.CustomerId == n.CustomerId && !consent.IsOptedIn)
                         : !n.CustomNotificationCampaignId.HasValue || _allowUnconsentedStagingRecipients
                           || _db.CustomerMarketingConsents.Any(consent => consent.TenantId == tenantId
                               && consent.CustomerId == n.CustomerId && consent.IsOptedIn)))
                     && (n.Status == NotificationStatus.Delivered ||
                         n.Status == NotificationStatus.PartiallyDelivered ||
                         (!_targetedDisabled && n.Type == NotificationType.Custom && n.CustomNotificationCampaignId.HasValue &&
                          n.Status == NotificationStatus.Processing))
                     && n.DisplayUntilUtc.HasValue
                     && n.DisplayUntilUtc > now)
            .OrderByDescending(n => n.CreatedAt)
            .Select(n => new
            {
                n.Id,
                n.Type,
                n.Title,
                n.Message,
                n.ShortMessage,
                n.LongMessage,
                n.MetadataJson,
                n.CreatedAt,
                n.ProcessedAt,
                DisplayUntilUtc = n.DisplayUntilUtc!.Value
            })
            .Take(25)
            .ToListAsync(ct);

        var news = rows.FirstOrDefault(n => n.Type != NotificationType.Custom && n.Type != NotificationType.PointsAdded);
        var levelChange = rows.FirstOrDefault(n => n.Type == NotificationType.LevelChanged);
        var pointsExpiring = rows.FirstOrDefault(n => n.Type == NotificationType.PointsExpiring);
        var birthdayBenefit = rows.FirstOrDefault(n => n.Type == NotificationType.BirthdayBenefitStarted);
        var pointsAdded = rows.FirstOrDefault(n => n.Type == NotificationType.PointsAdded);
        var customMessage = rows
            .Where(n => n.Type == NotificationType.Custom
                     && !string.IsNullOrWhiteSpace(n.ShortMessage)
                     && !string.IsNullOrWhiteSpace(n.LongMessage))
            .Select(n => new WalletCustomMessage(
                n.Id,
                n.Title,
                n.ShortMessage!,
                n.LongMessage!,
                n.DisplayUntilUtc,
                "\ud83d\udce3 %@"))
            .FirstOrDefault();
        var pointCampaignRows = rows.Where(n => n.Type == NotificationType.PointCampaignStarted).ToList();
        var monthlyProduct = await BuildMonthlyProductMessageAsync(ct);
        var pointsExpiringMessage = pointsExpiring is null
            ? null
            : await BuildPointsExpiringMessageAsync(loyaltyCardId, pointsExpiring.Id, pointsExpiring.Message, pointsExpiring.MetadataJson, ct);
        var birthdayBenefitMessage = birthdayBenefit is null
            ? null
            : await BuildBirthdayBenefitMessageAsync(loyaltyCardId, birthdayBenefit.MetadataJson, ct);
        var pointCampaignMessage = pointCampaignRows.Count == 0
            ? null
            : await BuildPointCampaignMessageAsync(
                loyaltyCardId,
                pointCampaignRows.Select(r => new WalletNotificationMessage(r.Id, r.Type, r.Title, r.Message, r.MetadataJson)),
                ct);
        var pointsAddedMessage = pointsAdded is null
            ? null
            : BuildPointsAddedMessage(pointsAdded.Id, pointsAdded.MetadataJson);

        var recentVisibleEvent = SelectRecentVisibleEvent(
            rows.Select(r => new WalletRecentVisibleEvent(r.Id, r.Type, r.CreatedAt, r.ProcessedAt, r.DisplayUntilUtc)),
            pointsExpiringMessage,
            monthlyProduct,
            birthdayBenefitMessage,
            pointCampaignMessage,
            customMessage,
            pointsAddedMessage,
            levelChange is not null,
            now);

        var context = new WalletNotificationContext(
            news is null
                ? null
                : new WalletNotificationMessage(news.Id, news.Type, news.Title, news.Message, news.MetadataJson),
            levelChange is null
                ? null
                : new WalletNotificationMessage(levelChange.Id, levelChange.Type, levelChange.Title, levelChange.Message, levelChange.MetadataJson),
            pointsExpiringMessage,
            monthlyProduct,
            birthdayBenefitMessage,
            pointCampaignMessage,
            customMessage,
            pointsAddedMessage,
            recentVisibleEvent);

        _logger.LogInformation(
            "WalletNotificationContext for card {CardId}: activeNotifications={NotificationCount}, recentVisibleEvent={RecentVisibleEvent}, levelChange={LevelChange}, pointsExpiring={PointsExpiring}, birthdayBenefit={BirthdayBenefit}, pointCampaign={PointCampaign}, monthlyProduct={MonthlyProduct}, customMessage={CustomMessage}, pointsAdded={PointsAdded}.",
            loyaltyCardId,
            rows.Count,
            recentVisibleEvent is null
                ? "null"
                : $"{recentVisibleEvent.Type} id={recentVisibleEvent.NotificationId} processedAt={recentVisibleEvent.ProcessedAt:O} createdAt={recentVisibleEvent.CreatedAt:O}",
            context.LevelChange is null ? "null" : $"{context.LevelChange.Type} id={context.LevelChange.Id}",
            context.PointsExpiring is null ? "null" : $"{context.PointsExpiring.Value} expires={context.PointsExpiring.ExpirationDate}",
            context.BirthdayBenefit is null ? "null" : $"{context.BirthdayBenefit.Value} year={context.BirthdayBenefit.BenefitYear}",
            context.PointCampaign is null ? "null" : $"{context.PointCampaign.Value} campaign={context.PointCampaign.CampaignId}",
            context.MonthlyProduct is null ? "null" : $"{context.MonthlyProduct.Value} reward={context.MonthlyProduct.RewardId}",
            context.CustomMessage is null ? "null" : $"{context.CustomMessage.ShortMessage} id={context.CustomMessage.NotificationId}",
            context.PointsAdded is null ? "null" : $"{context.PointsAdded.PointsAdded} pts id={context.PointsAdded.NotificationId}");

        if (recentVisibleEvent is not null)
        {
            _logger.LogInformation(
                "Recent visible Wallet event selected for card {CardId}: notification={NotificationId}, type={Type}, processedAt={ProcessedAt}.",
                loyaltyCardId,
                recentVisibleEvent.NotificationId,
                recentVisibleEvent.Type,
                recentVisibleEvent.ProcessedAt);
        }
        else
        {
            _logger.LogDebug("No recent visible Wallet event selected for card {CardId}.", loyaltyCardId);
        }

        return context;
    }

    private WalletRecentVisibleEvent? SelectRecentVisibleEvent(
        IEnumerable<WalletRecentVisibleEvent> events,
        WalletPointsExpiringMessage? pointsExpiring,
        WalletMonthlyProductMessage? monthlyProduct,
        WalletBirthdayBenefitMessage? birthdayBenefit,
        WalletPointCampaignMessage? pointCampaign,
        WalletCustomMessage? customMessage,
        WalletPointsAddedMessage? pointsAdded,
        bool hasLevelChange,
        DateTime nowUtc)
    {
        var priorityHours = GetVisibleEventPriorityHours();
        var threshold = nowUtc.AddHours(-priorityHours);

        var recent = events
            .Where(e => e.ProcessedAt.GetValueOrDefault(e.CreatedAt) >= threshold)
            .Where(e => IsSupportedAndAvailable(e, hasLevelChange, pointsExpiring, birthdayBenefit, pointCampaign, monthlyProduct, customMessage, pointsAdded))
            .OrderByDescending(e => e.ProcessedAt ?? e.CreatedAt)
            .ThenBy(e => RecentEventPriority(e.Type))
            .ThenByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.NotificationId)
            .FirstOrDefault();

        foreach (var candidate in events)
        {
            var effectiveAt = candidate.ProcessedAt.GetValueOrDefault(candidate.CreatedAt);
            var inWindow = effectiveAt >= threshold;
            var supported = IsSupportedAndAvailable(candidate, hasLevelChange, pointsExpiring, birthdayBenefit, pointCampaign, monthlyProduct, customMessage, pointsAdded);
            _logger.LogInformation(
                "Wallet recent event candidate: id={NotificationId}, type={Type}, createdAt={CreatedAt}, processedAt={ProcessedAt}, displayUntilUtc={DisplayUntilUtc}, threshold={Threshold}, inWindow={InWindow}, supportedAndAvailable={SupportedAndAvailable}.",
                candidate.NotificationId,
                candidate.Type,
                candidate.CreatedAt,
                candidate.ProcessedAt,
                candidate.DisplayUntilUtc,
                threshold,
                inWindow,
                supported);
        }

        if (recent is null)
        {
            var expiredCount = events.Count(e => e.ProcessedAt.GetValueOrDefault(e.CreatedAt) < threshold);
            if (expiredCount > 0)
            {
                _logger.LogDebug(
                    "Wallet recent event priority window expired for {ExpiredCount} notification(s). WindowHours={PriorityHours}.",
                    expiredCount,
                    priorityHours);
            }
        }

        return recent;
    }

    private int GetVisibleEventPriorityHours()
    {
        var raw = _configuration["LoyaltyNotifications:VisibleEventPriorityHours"];
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours) && hours > 0)
            return hours;

        if (!string.IsNullOrWhiteSpace(raw))
        {
            _logger.LogWarning(
                "Invalid LoyaltyNotifications:VisibleEventPriorityHours value '{Value}'. Falling back to 24 hours.",
                raw);
        }

        return 24;
    }

    private static bool IsSupportedAndAvailable(
        WalletRecentVisibleEvent candidate,
        bool hasLevelChange,
        WalletPointsExpiringMessage? pointsExpiring,
        WalletBirthdayBenefitMessage? birthdayBenefit,
        WalletPointCampaignMessage? pointCampaign,
        WalletMonthlyProductMessage? monthlyProduct,
        WalletCustomMessage? customMessage,
        WalletPointsAddedMessage? pointsAdded) =>
        candidate.Type switch
        {
            NotificationType.LevelChanged => hasLevelChange,
            NotificationType.PointsAdded => pointsAdded?.NotificationId == candidate.NotificationId,
            NotificationType.BirthdayBenefitStarted => birthdayBenefit is not null,
            NotificationType.PointsExpiring => pointsExpiring is not null,
            NotificationType.MonthlyProductStarted => monthlyProduct is not null,
            NotificationType.PointCampaignStarted => pointCampaign?.NotificationId == candidate.NotificationId,
            NotificationType.Custom => customMessage?.NotificationId == candidate.NotificationId,
            _ => false
        };

    private static int RecentEventPriority(NotificationType type) => type switch
    {
        NotificationType.LevelChanged => 1,
        NotificationType.PointsAdded => 2,
        NotificationType.BirthdayBenefitStarted => 3,
        NotificationType.PointsExpiring => 4,
        NotificationType.MonthlyProductStarted => 5,
        NotificationType.PointCampaignStarted => 6,
        NotificationType.Custom => 7,
        _ => 99
    };

    private static WalletPointsAddedMessage? BuildPointsAddedMessage(Guid notificationId, string? metadataJson)
    {
        if (!TryReadPointsAddedMetadata(metadataJson, out var pointsAdded, out var newTotal))
            return null;

        var pointLabel = pointsAdded == 1 ? "punto" : "puntos";
        return new WalletPointsAddedMessage(
            notificationId,
            pointsAdded,
            newTotal,
            $"{pointsAdded:N0} {pointLabel}",
            "\ud83c\udf89 Sumaste %@");
    }

    private static bool TryReadPointsAddedMetadata(string? metadataJson, out int pointsAdded, out int newTotal)
    {
        pointsAdded = 0;
        newTotal = 0;

        if (string.IsNullOrWhiteSpace(metadataJson))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(metadataJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("pointsAdded", out var pointsProp) ||
                !pointsProp.TryGetInt32(out pointsAdded) ||
                pointsAdded <= 0)
            {
                return false;
            }

            if (root.TryGetProperty("newTotal", out var totalProp))
                totalProp.TryGetInt32(out newTotal);

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<WalletBirthdayBenefitMessage?> BuildBirthdayBenefitMessageAsync(
        Guid loyaltyCardId,
        string? metadataJson,
        CancellationToken ct)
    {
        var timeZoneId = TryReadTimeZone(metadataJson) ?? "America/Tijuana";
        var timeZone = PointsExpirationNotificationReadService.ResolveTimeZone(timeZoneId);
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, timeZone).Date);

        var row = await (
            from card in _db.LoyaltyCards.AsNoTracking()
            join customer in _db.Customers.AsNoTracking() on card.CustomerId equals customer.Id
            where card.TenantId == _tenantContext.RequireTenantId()
               && customer.TenantId == _tenantContext.RequireTenantId()
               && card.Id == loyaltyCardId
               && card.IsActive
               && customer.IsActive
               && customer.DateOfBirth != Customer.BirthdayNotCaptured
               && customer.DateOfBirth.Month == localDate.Month
            select new
            {
                customer.DateOfBirth
            })
            .FirstOrDefaultAsync(ct);

        if (row is null)
        {
            _logger.LogDebug("Birthday benefit wallet field skipped for card {CardId}: no active birthday period.", loyaltyCardId);
            return null;
        }

        var tenantId = _tenantContext.RequireTenantId();
        var snapshot = ProgramConfigSnapshot.FromEntries(await _db.ProgramConfigs.AsNoTracking().Where(c => c.TenantId == tenantId).ToListAsync(ct));
        var multiplier = Math.Max(1, snapshot.BirthdayMultiplier);
        var multiplierText = FormatBirthdayMultiplier(multiplier);
        var displayUntilLocalDate = new DateOnly(localDate.Year, localDate.Month, DateTime.DaysInMonth(localDate.Year, localDate.Month));

        return new WalletBirthdayBenefitMessage(
            localDate.Year,
            multiplier,
            displayUntilLocalDate,
            multiplierText,
            "\ud83c\udf82 Tu beneficio de cumplea\u00f1os est\u00e1 activo: %@",
            $"Este mes obtienes {multiplierText} en todas tus compras.");
    }

    private async Task<WalletMonthlyProductMessage?> BuildMonthlyProductMessageAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var product = await _db.RewardCatalogItems
            .AsNoTracking()
            .Where(r => r.TenantId == _tenantContext.RequireTenantId()
                     && r.IsMonthlyProduct
                     && r.IsActive
                     && r.ValidFrom.HasValue
                     && r.ValidTo.HasValue
                     && r.ValidFrom.Value <= now
                     && r.ValidTo.Value >= now)
            .OrderBy(r => r.ValidFrom)
            .Select(r => new
            {
                r.Id,
                r.Name,
                r.PointsCost,
                ValidToUtc = r.ValidTo!.Value
            })
            .FirstOrDefaultAsync(ct);

        if (product is null)
        {
            _logger.LogDebug("Monthly product wallet field skipped: no active monthly product.");
            return null;
        }

        var timeZone = PointsExpirationNotificationReadService.ResolveTimeZone("America/Tijuana");
        var validToLocalDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(product.ValidToUtc, timeZone).Date);
        return new WalletMonthlyProductMessage(
            product.Id,
            product.Name,
            product.PointsCost,
            product.ValidToUtc,
            validToLocalDate,
            product.Name,
            "\ud83c\udf81 Nuevo Producto del mes: %@",
            $"{product.Name}\n\n{product.PointsCost:N0} pts\n\nDisponible hasta {FormatDate(validToLocalDate)}");
    }

    private async Task<WalletPointCampaignMessage?> BuildPointCampaignMessageAsync(
        Guid loyaltyCardId,
        IEnumerable<WalletNotificationMessage> notifications,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var notificationList = notifications.ToList();
        var card = await (
            from loyaltyCard in _db.LoyaltyCards.AsNoTracking()
            join customer in _db.Customers.AsNoTracking() on loyaltyCard.CustomerId equals customer.Id
            where loyaltyCard.TenantId == _tenantContext.RequireTenantId()
               && customer.TenantId == _tenantContext.RequireTenantId()
               && loyaltyCard.Id == loyaltyCardId
               && loyaltyCard.IsActive
               && customer.IsActive
            select new
            {
                loyaltyCard.SerialNumber,
                loyaltyCard.Level
            })
            .FirstOrDefaultAsync(ct);

        if (card is null)
        {
            _logger.LogInformation("Point campaign wallet field omitted for card {CardId}: inactive or missing card/customer.", loyaltyCardId);
            return null;
        }

        var activeCampaigns = await _db.PointCampaigns
            .AsNoTracking()
            .Where(c => c.TenantId == _tenantContext.RequireTenantId()
                     && c.IsActive
                     && c.StartsAtUtc <= now
                     && c.EndsAtUtc >= now)
            .ToListAsync(ct);
        var levelRanks = await BuildLevelRanksAsync(ct);
        var eligibleCampaigns = activeCampaigns
            .Where(c => c.AppliesToLevel(card.Level, levelRanks))
            .ToList();
        var notifiedCampaign = notificationList
            .Select(notification => new
            {
                Notification = notification,
                Campaign = TryReadPointCampaignId(notification.MetadataJson, out var campaignId)
                    ? eligibleCampaigns.FirstOrDefault(c => c.Id == campaignId)
                    : null
            })
            .FirstOrDefault(x => x.Campaign is not null);

        if (notifiedCampaign is not null)
        {
            _logger.LogInformation(
                "Point campaign wallet field selected from recent processed notification for serial {Serial}: notification={NotificationId}, campaign={CampaignId}.",
                card.SerialNumber,
                notifiedCampaign.Notification.Id,
                notifiedCampaign.Campaign!.Id);
            return BuildPointCampaignMessage(notifiedCampaign.Campaign!, notifiedCampaign.Notification, card.SerialNumber);
        }

        var bestCampaign = PointCampaignNotificationReadService.SelectBestCampaign(eligibleCampaigns, card.Level, levelRanks);

        if (bestCampaign is null)
        {
            _logger.LogInformation(
                "Point campaign wallet field omitted for serial {Serial}: no active eligible campaign for level {Level}.",
                card.SerialNumber,
                card.Level);
            return null;
        }

        var matchingNotification = notificationList.FirstOrDefault(n =>
            TryReadPointCampaignId(n.MetadataJson, out var campaignId) &&
            campaignId == bestCampaign.Id);

        if (matchingNotification is null)
        {
            _logger.LogInformation(
                "Point campaign wallet field omitted for serial {Serial}: best campaign {CampaignId} has no active processed notification.",
                card.SerialNumber,
                bestCampaign.Id);
            return null;
        }

        return BuildPointCampaignMessage(bestCampaign, matchingNotification, card.SerialNumber);
    }

    private static WalletPointCampaignMessage BuildPointCampaignMessage(
        PointCampaign campaign,
        WalletNotificationMessage notification,
        string serialNumber)
    {
        var timeZoneId = TryReadTimeZone(notification.MetadataJson) ?? "America/Tijuana";
        var timeZone = PointsExpirationNotificationReadService.ResolveTimeZone(timeZoneId);
        var endsAtLocalDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(campaign.EndsAtUtc, timeZone).Date);
        var value = $"{campaign.Name} \u00b7 Gana puntos x{Math.Max(1, campaign.Multiplier).ToString(CultureInfo.InvariantCulture)}";
        var backValue = $"{campaign.Name}\n\n{value}\n\nVigente hasta {FormatDate(endsAtLocalDate)}";

        if (campaign.MinimumPurchaseAmount.HasValue)
            backValue += $"\n\nCompra m\u00ednima: ${campaign.MinimumPurchaseAmount.Value:N0} MXN";

        return new WalletPointCampaignMessage(
            notification.Id,
            campaign.Id,
            campaign.Name,
            campaign.Multiplier,
            campaign.MinimumPurchaseAmount,
            campaign.EndsAtUtc,
            endsAtLocalDate,
            value,
            "\ud83c\udf89 %@",
            backValue);
    }

    private static string FormatDate(DateOnly date) =>
        date.ToDateTime(TimeOnly.MinValue).ToString("dd MMM yyyy", SpanishMexico);

    private static string FormatBirthdayMultiplier(int multiplier) =>
        $"Puntos x{Math.Max(1, multiplier).ToString(CultureInfo.InvariantCulture)}";

    private static string FormatMultiplier(int multiplier) =>
        $"Puntos x{Math.Max(1, multiplier).ToString(CultureInfo.InvariantCulture)}";

    private async Task<IReadOnlyDictionary<string, int>> BuildLevelRanksAsync(CancellationToken ct)
    {
        var levels = await _tenantLevels.GetActiveLevelsAsync(ct);
        return levels.ToDictionary(
            level => level.Name,
            level => level.SortOrder,
            StringComparer.OrdinalIgnoreCase);
    }

    private async Task<WalletPointsExpiringMessage?> BuildPointsExpiringMessageAsync(
        Guid loyaltyCardId,
        Guid notificationId,
        string message,
        string? metadataJson,
        CancellationToken ct)
    {
        if (!TryReadPointsExpirationMetadata(metadataJson, out var expirationDate, out var timeZoneId))
            return null;

        var tenantId = _tenantContext.RequireTenantId();
        var (startUtc, endUtc) = PointsExpirationNotificationReadService.GetLocalDateUtcWindow(expirationDate, timeZoneId);
        var points = await _db.PointLots
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId
                     && l.LoyaltyCardId == loyaltyCardId
                     && l.RemainingAmount > 0
                     && l.ExpiresAt >= startUtc
                     && l.ExpiresAt < endUtc)
            .SumAsync(l => (int?)l.RemainingAmount, ct) ?? 0;

        return points <= 0
            ? null
            : new WalletPointsExpiringMessage(
                notificationId,
                points,
                expirationDate,
                $"{points:N0} pts",
                "\u26a0\ufe0f %@ vencer\u00e1n pronto.",
                message);
    }

    private static bool TryReadPointsExpirationMetadata(
        string? metadataJson,
        out DateOnly expirationDate,
        out string timeZoneId)
    {
        expirationDate = default;
        timeZoneId = "America/Tijuana";

        if (string.IsNullOrWhiteSpace(metadataJson))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(metadataJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("expirationDate", out var dateProp) ||
                !DateOnly.TryParse(dateProp.GetString(), out expirationDate))
            {
                return false;
            }

            if (root.TryGetProperty("timeZoneId", out var timeZoneProp) &&
                !string.IsNullOrWhiteSpace(timeZoneProp.GetString()))
            {
                timeZoneId = timeZoneProp.GetString()!;
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadPointCampaignId(string? metadataJson, out Guid campaignId)
    {
        campaignId = Guid.Empty;

        if (string.IsNullOrWhiteSpace(metadataJson))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(metadataJson);
            return doc.RootElement.TryGetProperty("campaignId", out var prop) &&
                   Guid.TryParse(prop.GetString(), out campaignId);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? TryReadTimeZone(string? metadataJson)
    {
        if (string.IsNullOrWhiteSpace(metadataJson))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(metadataJson);
            return doc.RootElement.TryGetProperty("timeZoneId", out var prop) &&
                   !string.IsNullOrWhiteSpace(prop.GetString())
                ? prop.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
