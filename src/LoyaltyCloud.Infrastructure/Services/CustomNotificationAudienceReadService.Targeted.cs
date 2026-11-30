using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace LoyaltyCloud.Infrastructure.Services;

internal sealed partial class CustomNotificationAudienceReadService
{
    private const int MaxSelectedCustomers = 500;
    private const int MaxCampaignRecipients = 10_000;

    public async Task<TargetedAudiencePageDto> BrowseTargetedAsync(
        TargetedAudienceCriteria criteria, int page, int pageSize, CancellationToken ct = default)
    {
        ValidateTargeting(criteria, forCampaign: false);
        if (page < 1 || pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(page), "La página debe ser positiva y contener como máximo 100 clientes.");

        var query = await BuildTargetedQueryAsync(criteria, ct);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.CustomerName).ThenBy(x => x.CustomerId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new TargetedAudiencePageDto(page, pageSize, total,
            rows.Select(x => new TargetedAudienceCustomerDto(x.CustomerId, x.CustomerName, x.SerialNumber,
                x.ProgramType, x.CurrentPoints, x.Level, x.CurrentStamps,
                x.MaxStamps.HasValue && x.CurrentStamps.HasValue ? x.MaxStamps - x.CurrentStamps : null,
                x.HasAvailableReward, x.AppleCount > 0, x.GoogleCount > 0, x.RegisteredAtUtc,
                x.CustomerActive && x.CardActive, x.HasMarketingConsent)).ToList(),
            _allowUnconsentedStagingRecipients);
    }

    public async Task<CustomNotificationAudiencePreviewDto> PreviewTargetedAsync(
        string audienceType, TargetedAudienceCriteria criteria, int sampleSize, CancellationToken ct = default)
    {
        ValidateMode(audienceType, criteria);
        var query = await BuildTargetedQueryAsync(criteria, ct);
        await ValidateSelectedIdsAsync(audienceType, criteria, query, ct);
        var matched = await query.CountAsync(ct);
        var eligible = query.Where(x => x.CustomerActive && x.CardActive &&
            (_allowUnconsentedStagingRecipients || x.HasMarketingConsent));
        var reachable = eligible.Where(x => x.AppleCount > 0 || x.GoogleCount > 0);
        var count = await reachable.CountAsync(ct);
        var apple = await reachable.CountAsync(x => x.AppleCount > 0, ct);
        var google = await reachable.CountAsync(x => x.GoogleCount > 0, ct);
        var withoutWallet = await eligible.CountAsync(x => x.AppleCount == 0 && x.GoogleCount == 0, ct);
        var excludedInactive = await query.CountAsync(x => !x.CustomerActive || !x.CardActive, ct);
        var excludedNoConsent = _allowUnconsentedStagingRecipients ? 0 :
            await query.CountAsync(x => x.CustomerActive && x.CardActive && !x.HasMarketingConsent, ct);
        var sample = await reachable.OrderBy(x => x.CustomerName).ThenBy(x => x.CustomerId)
            .Take(Math.Clamp(sampleSize, 1, 100)).Select(x => new CustomNotificationAudienceRecipientDto(
                x.CustomerId, x.LoyaltyCardId, x.CustomerName, x.SerialNumber,
                x.Level, x.CurrentPoints, x.AppleCount, x.GoogleCount)).ToListAsync(ct);
        var warnings = new List<string>();
        if (excludedInactive > 0) warnings.Add($"{excludedInactive:N0} cliente(s) no están activos.");
        if (excludedNoConsent > 0) warnings.Add($"{excludedNoConsent:N0} cliente(s) no han autorizado mensajes promocionales.");
        if (withoutWallet > 0) warnings.Add($"{withoutWallet:N0} cliente(s) no tienen un pase Wallet alcanzable.");
        if (_allowUnconsentedStagingRecipients)
            warnings.Add("Modo QA de STG: se incluyen tarjetas sin consentimiento promocional. Usa solo clientes de prueba autorizados.");
        if (count == 0) warnings.Add("No hay destinatarios elegibles para este mensaje.");
        var resolved = await ResolveTargetedAsync(audienceType, criteria, ct);
        var distribution = await reachable.GroupBy(x => x.Level)
            .Select(x => new CustomNotificationLevelDistributionDto(x.Key, x.Count())).ToListAsync(ct);
        return new CustomNotificationAudiencePreviewDto(audienceType, count, withoutWallet,
            distribution,
            sample, _allowUnconsentedStagingRecipients
                ? "Modo QA de STG: destinatarios de prueba activos con Wallet alcanzable; consentimiento no requerido."
                : audienceType == CustomNotificationCampaign.AudienceSelectedCustomers
                ? "Clientes elegidos manualmente, activos, con consentimiento y Wallet alcanzable."
                : "Todos los clientes que coinciden con los filtros, activos, con consentimiento y Wallet alcanzable.",
            warnings, apple, google, matched, excludedInactive,
            TargetedAudienceFingerprint.Compute(resolved), excludedNoConsent,
            _allowUnconsentedStagingRecipients);
    }

    public async Task<IReadOnlyList<CustomNotificationAudienceRecipientDto>> ResolveTargetedAsync(
        string audienceType, TargetedAudienceCriteria criteria, CancellationToken ct = default)
    {
        ValidateMode(audienceType, criteria);
        var query = await BuildTargetedQueryAsync(criteria, ct);
        await ValidateSelectedIdsAsync(audienceType, criteria, query, ct);
        var rows = await query.Where(x => x.CustomerActive && x.CardActive &&
                (_allowUnconsentedStagingRecipients || x.HasMarketingConsent)
                && (x.AppleCount > 0 || x.GoogleCount > 0))
            .OrderBy(x => x.CustomerId).Take(MaxCampaignRecipients + 1)
            .Select(x => new CustomNotificationAudienceRecipientDto(x.CustomerId, x.LoyaltyCardId,
                x.CustomerName, x.SerialNumber, x.Level, x.CurrentPoints, x.AppleCount, x.GoogleCount))
            .ToListAsync(ct);
        if (rows.Count > MaxCampaignRecipients)
            throw new InvalidOperationException("La audiencia supera el límite de 10,000 clientes; divide el envío en campañas más pequeñas.");
        return rows;
    }

    private static void ValidateMode(string audienceType, TargetedAudienceCriteria criteria)
    {
        ValidateTargeting(criteria, forCampaign: true);
        if (string.Equals(audienceType, CustomNotificationCampaign.AudienceSelectedCustomers, StringComparison.OrdinalIgnoreCase))
        {
            if (criteria.CustomerIds is null || criteria.CustomerIds.Count is < 1 or > MaxSelectedCustomers)
                throw new ArgumentException("Selecciona entre 1 y 500 clientes.");
        }
        else if (string.Equals(audienceType, CustomNotificationCampaign.AudienceFilteredCustomers, StringComparison.OrdinalIgnoreCase))
        {
            if (criteria.CustomerIds is { Count: > 0 })
                throw new ArgumentException("Una audiencia filtrada no admite IDs seleccionados; utiliza Seleccionar clientes.");
            if (!HasFilter(criteria))
                throw new ArgumentException("Selecciona al menos un filtro o utiliza Todos los clientes.");
        }
        else throw new ArgumentException("Tipo de audiencia dirigida no válido.");
    }

    private static bool HasFilter(TargetedAudienceCriteria c) =>
        !string.IsNullOrWhiteSpace(c.Search) || !string.IsNullOrWhiteSpace(c.MemberSerial) ||
        c.RegisteredFromUtc.HasValue || c.RegisteredBeforeUtc.HasValue || c.IsActive.HasValue ||
        c.ProgramType.HasValue || c.WalletProvider.HasValue || c.MinimumPoints.HasValue ||
        c.MaximumPoints.HasValue || !string.IsNullOrWhiteSpace(c.Level) || c.MinimumStamps.HasValue ||
        c.MaximumStamps.HasValue || c.StampsRemaining.HasValue || c.HasAvailableReward.HasValue ||
        c.InactiveDays.HasValue || c.RegisteredWithinDays.HasValue || !string.IsNullOrWhiteSpace(c.BirthdayPeriod);

    private static void ValidateTargeting(TargetedAudienceCriteria c, bool forCampaign)
    {
        if (c.CustomerIds is { Count: > MaxSelectedCustomers } ||
            c.CustomerIds?.Any(x => x == Guid.Empty) == true ||
            c.CustomerIds?.Distinct().Count() != c.CustomerIds?.Count)
            throw new ArgumentException("La selección contiene clientes repetidos o identificadores inválidos.");
        if (c.Search?.Length > 100 || c.MemberSerial?.Length > 100 || c.Level?.Length > 100)
            throw new ArgumentException("Un filtro de texto es demasiado largo.");
        if (c.RegisteredFromUtc >= c.RegisteredBeforeUtc ||
            c.MinimumPoints is < 0 || c.MaximumPoints is < 0 || c.MinimumPoints > c.MaximumPoints ||
            c.MinimumStamps is < 0 || c.MaximumStamps is < 0 || c.MinimumStamps > c.MaximumStamps ||
            c.StampsRemaining is < 0 || c.InactiveDays is < 1 or > 3650 ||
            c.RegisteredWithinDays is < 1 or > 3650)
            throw new ArgumentException("Los rangos de audiencia no son válidos.");
        if (forCampaign && c.IsActive == false)
            throw new ArgumentException("No se pueden enviar mensajes a clientes inactivos.");
    }

    private static async Task ValidateSelectedIdsAsync(string audienceType, TargetedAudienceCriteria criteria,
        IQueryable<TargetedRow> query, CancellationToken ct)
    {
        if (!string.Equals(audienceType, CustomNotificationCampaign.AudienceSelectedCustomers, StringComparison.OrdinalIgnoreCase)) return;
        var count = await query.Select(x => x.CustomerId).Distinct().CountAsync(ct);
        if (count != criteria.CustomerIds!.Count)
            throw new ArgumentException("La selección contiene clientes que no pertenecen a este negocio o no existen.");
    }

    private async Task<IQueryable<TargetedRow>> BuildTargetedQueryAsync(TargetedAudienceCriteria criteria, CancellationToken ct)
    {
        var tenantId = _tenantContext.RequireTenantId();
        var tenant = await _db.Tenants.AsNoTracking().Where(x => x.Id == tenantId)
            .Select(x => new { x.ProgramType, x.TimeZoneId }).SingleAsync(ct);
        var program = tenant.ProgramType;
        var isPoints = program == LoyaltyProgramType.Points;
        var isStamps = program == LoyaltyProgramType.Stamps;
        if ((criteria.MinimumPoints.HasValue || criteria.MaximumPoints.HasValue || !string.IsNullOrWhiteSpace(criteria.Level)) && !isPoints)
            throw new ArgumentException("Los filtros de puntos y nivel sólo aplican a programas de puntos.");
        if ((criteria.MinimumStamps.HasValue || criteria.MaximumStamps.HasValue || criteria.StampsRemaining.HasValue) && !isStamps)
            throw new ArgumentException("Los filtros de sellos sólo aplican a programas de sellos.");
        if (criteria.HasAvailableReward.HasValue && !isStamps)
            throw new ArgumentException("El filtro de recompensa disponible sólo está verificado para programas de sellos.");

        var query = from card in _db.LoyaltyCards.AsNoTracking()
                    join customer in _db.Customers.AsNoTracking() on card.CustomerId equals customer.Id
                    where card.TenantId == tenantId && customer.TenantId == tenantId
                    select new TargetedRow
                    {
                        CustomerId = customer.Id, LoyaltyCardId = card.Id, CustomerName = customer.FullName,
                        Email = customer.Email, SerialNumber = card.SerialNumber, Level = card.Level,
                        CurrentPoints = card.CurrentPoints, RegisteredAtUtc = customer.CreatedAt,
                        DateOfBirth = customer.DateOfBirth, CustomerActive = customer.IsActive, CardActive = card.IsActive,
                        ProgramType = program.ToString(),
                        HasMarketingConsent = _db.CustomerMarketingConsents.Any(x => x.TenantId == tenantId
                            && x.CustomerId == customer.Id && x.IsOptedIn),
                        AppleCount = _db.DeviceRegistrations.Count(x => x.TenantId == tenantId && x.SerialNumber == card.SerialNumber),
                        GoogleCount = _db.MemberDigitalWallets.Count(x => x.TenantId == tenantId && x.LoyaltyCardId == card.Id
                            && x.Provider == DigitalWalletProvider.Google && x.Status == DigitalWalletStatus.Active
                            && x.ExternalClassId != "" && x.ExternalObjectId != ""),
                        CurrentStamps = _db.StampCycles.Where(x => x.TenantId == tenantId && x.LoyaltyCardSerialNumber == card.SerialNumber)
                            .OrderByDescending(x => x.Sequence).Select(x => (int?)x.CurrentStamps).FirstOrDefault(),
                        MaxStamps = (from cycle in _db.StampCycles
                                     join version in _db.StampProgramVersions on cycle.StampProgramVersionId equals version.Id
                                     where cycle.TenantId == tenantId && version.TenantId == tenantId
                                         && cycle.LoyaltyCardSerialNumber == card.SerialNumber
                                     orderby cycle.Sequence descending
                                     select (int?)version.MaxStamps).FirstOrDefault(),
                        HasAvailableReward = _db.EarnedStampRewards.Any(x => x.TenantId == tenantId
                            && x.Status == EarnedStampRewardStatus.Available
                            && _db.StampCycles.Any(c => c.TenantId == tenantId && c.Id == x.StampCycleId
                                && c.LoyaltyCardSerialNumber == card.SerialNumber)),
                        LastCommercialActivityAtUtc = isPoints
                            ? _db.PointTransactions.Where(x => x.TenantId == tenantId && x.LoyaltyCardId == card.Id
                                && x.Type == TransactionType.Purchase).Max(x => (DateTime?)x.CreatedAt)
                            : _db.StampTransactions.Where(x => x.TenantId == tenantId && x.Type == StampTransactionType.Earn
                                && _db.StampCycles.Any(c => c.TenantId == tenantId && c.Id == x.StampCycleId
                                    && c.LoyaltyCardSerialNumber == card.SerialNumber)).Max(x => (DateTime?)x.CreatedAt)
                    };

        if (criteria.CustomerIds is { Count: > 0 }) query = query.Where(x => criteria.CustomerIds.Contains(x.CustomerId));
        if (!string.IsNullOrWhiteSpace(criteria.Search))
        {
            var search = criteria.Search.Trim();
            var searchedId = Guid.TryParse(search, out var id) ? id : Guid.Empty;
            query = query.Where(x => x.CustomerId == searchedId || x.CustomerName.Contains(search)
                || x.Email.Contains(search) || x.SerialNumber.Contains(search));
        }
        if (!string.IsNullOrWhiteSpace(criteria.MemberSerial))
        {
            var serial = criteria.MemberSerial.Trim();
            query = query.Where(x => x.SerialNumber == serial);
        }
        if (criteria.RegisteredFromUtc is { } from) query = query.Where(x => x.RegisteredAtUtc >= from);
        if (criteria.RegisteredBeforeUtc is { } before) query = query.Where(x => x.RegisteredAtUtc < before);
        if (criteria.IsActive is { } active) query = query.Where(x => x.CustomerActive == active && x.CardActive == active);
        if (criteria.ProgramType is { } desiredProgram && desiredProgram != program) query = query.Where(_ => false);
        if (criteria.WalletProvider == DigitalWalletProvider.Apple) query = query.Where(x => x.AppleCount > 0);
        if (criteria.WalletProvider == DigitalWalletProvider.Google) query = query.Where(x => x.GoogleCount > 0);
        if (criteria.MinimumPoints is { } minPoints) query = query.Where(x => x.CurrentPoints >= minPoints);
        if (criteria.MaximumPoints is { } maxPoints) query = query.Where(x => x.CurrentPoints <= maxPoints);
        if (!string.IsNullOrWhiteSpace(criteria.Level))
        {
            var level = criteria.Level.Trim();
            query = query.Where(x => x.Level == level);
        }
        if (criteria.MinimumStamps is { } minStamps) query = query.Where(x => x.CurrentStamps >= minStamps);
        if (criteria.MaximumStamps is { } maxStamps) query = query.Where(x => x.CurrentStamps <= maxStamps);
        if (criteria.StampsRemaining is { } remaining) query = query.Where(x => x.MaxStamps - x.CurrentStamps == remaining);
        if (criteria.HasAvailableReward is { } reward) query = query.Where(x => x.HasAvailableReward == reward);
        if (criteria.RegisteredWithinDays is { } recentDays)
        {
            var cutoff = DateTime.UtcNow.AddDays(-recentDays);
            query = query.Where(x => x.RegisteredAtUtc >= cutoff);
        }
        if (criteria.InactiveDays is { } inactiveDays)
        {
            var cutoff = DateTime.UtcNow.AddDays(-inactiveDays);
            query = query.Where(x => x.RegisteredAtUtc < cutoff
                && (x.LastCommercialActivityAtUtc == null || x.LastCommercialActivityAtUtc < cutoff));
        }
        if (!string.IsNullOrWhiteSpace(criteria.BirthdayPeriod))
            query = ApplyBirthdayFilter(query, criteria, tenant.TimeZoneId);
        return query;
    }

    private static IQueryable<TargetedRow> ApplyBirthdayFilter(IQueryable<TargetedRow> query,
        TargetedAudienceCriteria criteria, string timeZoneId)
    {
        var days = BirthdayAudienceDates.Resolve(criteria, DateTime.UtcNow, timeZoneId).ToList();
        return query.Where(x => x.DateOfBirth != Customer.BirthdayNotCaptured
            && days.Contains(x.DateOfBirth.Month * 100 + x.DateOfBirth.Day));
    }

    private sealed class TargetedRow
    {
        public Guid CustomerId { get; init; }
        public Guid LoyaltyCardId { get; init; }
        public string CustomerName { get; init; } = "";
        public string Email { get; init; } = "";
        public string SerialNumber { get; init; } = "";
        public string Level { get; init; } = "";
        public string ProgramType { get; init; } = "";
        public int CurrentPoints { get; init; }
        public DateTime RegisteredAtUtc { get; init; }
        public DateTime DateOfBirth { get; init; }
        public bool CustomerActive { get; init; }
        public bool CardActive { get; init; }
        public bool HasMarketingConsent { get; init; }
        public int AppleCount { get; init; }
        public int GoogleCount { get; init; }
        public int? CurrentStamps { get; init; }
        public int? MaxStamps { get; init; }
        public bool HasAvailableReward { get; init; }
        public DateTime? LastCommercialActivityAtUtc { get; init; }
    }
}
