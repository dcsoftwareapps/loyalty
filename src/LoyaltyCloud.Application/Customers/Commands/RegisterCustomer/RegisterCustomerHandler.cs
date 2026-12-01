using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Customers;
using LoyaltyCloud.Common.Extensions;
using LoyaltyCloud.Common.Results;
using LoyaltyCloud.Common.Services;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Domain.Repositories;
using LoyaltyCloud.Domain.ValueObjects;
using MediatR;
using Microsoft.Extensions.Logging;

namespace LoyaltyCloud.Application.Customers.Commands.RegisterCustomer;

/// <summary>
/// Implementa el alta de cliente:
/// <list type="number">
///   <item>Verifica unicidad de email.</item>
///   <item>Resuelve referidor (si se proveyó serial).</item>
///   <item>Crea Customer + LoyaltyCard con serial determinista.</item>
///   <item>Aplica bono de bienvenida (con su <c>PointTransaction</c>).</item>
///   <item>Aplica bono al referidor si aplica.</item>
///   <item>Commit en una sola unidad de trabajo.</item>
///   <item>Genera .pkpass y devuelve URL de descarga.</item>
/// </list>
/// </summary>
public sealed class RegisterCustomerHandler
    : IRequestHandler<RegisterCustomerCommand, Result<RegisterCustomerResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly ILoyaltyCardRepository _cards;
    private readonly IPointTransactionRepository _transactions;
    private readonly IPointLotRepository _pointLots;
    private readonly IProgramConfigRepository _config;
    private readonly IPassGeneratorService _passes;
    private readonly IStorageService _storage;
    private readonly ILevelCalculationService _levels;
    private readonly ITenantLoyaltyLevelReadService _tenantLevels;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantProgramReadService _programs;
    private readonly IStampProgramService _stamps;
    private readonly IDateTimeProvider _dt;
    private readonly ICurrentUserService _currentUser;
    private readonly IUnitOfWork _uow;
    private readonly IMarketingConsentWriter _marketingConsent;
    private readonly ILogger<RegisterCustomerHandler> _logger;

    public RegisterCustomerHandler(
        ICustomerRepository customers,
        ILoyaltyCardRepository cards,
        IPointTransactionRepository transactions,
        IPointLotRepository pointLots,
        IProgramConfigRepository config,
        IPassGeneratorService passes,
        IStorageService storage,
        ILevelCalculationService levels,
        ITenantLoyaltyLevelReadService tenantLevels,
        ITenantContext tenantContext,
        IDateTimeProvider dt,
        ICurrentUserService currentUser,
        IUnitOfWork uow,
        ILogger<RegisterCustomerHandler> logger,
        ITenantProgramReadService programs,
        IStampProgramService stamps,
        IMarketingConsentWriter marketingConsent)
    {
        _customers = customers;
        _cards = cards;
        _transactions = transactions;
        _pointLots = pointLots;
        _config = config;
        _passes = passes;
        _storage = storage;
        _levels = levels;
        _tenantLevels = tenantLevels;
        _tenantContext = tenantContext;
        _dt = dt;
        _currentUser = currentUser;
        _uow = uow;
        _logger = logger;
        _programs = programs;
        _stamps = stamps;
        _marketingConsent = marketingConsent;
    }

    /// <inheritdoc />
    public async Task<Result<RegisterCustomerResponse>> Handle(
        RegisterCustomerCommand command,
        CancellationToken ct)
    {
        // 1. Email único
        var tenantId = _tenantContext.RequireTenantId();
        var isPoints = await _programs.GetCurrentAsync(ct) == LoyaltyProgramType.Points;
        var stampProgram = isPoints ? null : await _stamps.GetActiveAsync(ct);
        if (!isPoints && stampProgram is null)
            return Result.Fail<RegisterCustomerResponse>("El programa de Sellos no tiene una configuracion activa.");
        var normalizedPhone = string.IsNullOrWhiteSpace(command.Phone)
            ? null
            : CustomerPhoneNormalizer.Normalize(command.Phone);
        if (!string.IsNullOrWhiteSpace(normalizedPhone) &&
            await _customers.GetByNormalizedPhoneAsync(normalizedPhone, ct) is not null)
        {
            return Result.Fail<RegisterCustomerResponse>(
                "Ya existe un cliente con ese telefono en el tenant actual.");
        }

        var emailNormalized = command.Email.Trim().ToLowerInvariant();
        if (await _customers.EmailExistsAsync(emailNormalized, ct))
            return Result.Fail<RegisterCustomerResponse>($"Ya existe un cliente con email {emailNormalized}.");

        // 2. Resolver referidor (si aplica)
        LoyaltyCard? referrerCard = null;
        Guid? referredBy = null;
        if (!string.IsNullOrWhiteSpace(command.ReferredBySerialNumber))
        {
            referrerCard = await _cards.GetBySerialNumberAsync(command.ReferredBySerialNumber, ct);
            if (referrerCard is null)
                return Result.Fail<RegisterCustomerResponse>(
                    $"No se encontró la tarjeta de referido '{command.ReferredBySerialNumber}'.");
            if (referrerCard.TenantId != tenantId || !referrerCard.IsActive)
                return Result.Fail<RegisterCustomerResponse>(
                    $"No se encontró la tarjeta de referido '{command.ReferredBySerialNumber}'.");

            var referrer = await _customers.GetByIdAsync(referrerCard.CustomerId, ct);
            if (referrer is null || !referrer.IsActive)
                return Result.Fail<RegisterCustomerResponse>(
                    $"No se encontró la tarjeta de referido '{command.ReferredBySerialNumber}'.");

            referredBy = referrerCard.CustomerId;
        }

        var now = _dt.UtcNow;
        var operatorName = _currentUser.UserName ?? "system";

        // 3. Crear Customer + Card
        var customerId = Guid.NewGuid();
        var customer = new Customer(
            id: customerId,
            tenantId: tenantId,
            fullName: command.FullName,
            email: emailNormalized,
            dateOfBirth: command.DateOfBirth,
            createdAtUtc: now,
            phone: command.Phone,
            referredBy: referredBy);

        var cardId = Guid.NewGuid();
        var serial = customerId.ToString("N").ToSerialNumber();
        var card = new LoyaltyCard(cardId, tenantId, customerId, serial, now);

        await _customers.AddAsync(customer, ct);
        await _cards.AddAsync(card, ct);
        if (command.MarketingConsentOptIn)
            await _marketingConsent.RecordAsync(customerId, true, "public-join", ct);
        if (stampProgram is not null) _stamps.AddInitialCycle(card, stampProgram, now);

        // 4. Snapshot de config y bono de bienvenida
        var snapshot = isPoints ? ProgramConfigSnapshot.FromEntries(await _config.GetAllAsync(ct)) : null;
        var tenantLevels = isPoints ? await _tenantLevels.GetActiveLevelsAsync(ct) : [];

        if (snapshot is not null && snapshot.WelcomeBonusPoints > 0)
        {
            card.EarnPoints(snapshot.WelcomeBonusPoints, TransactionType.BonusWelcome, snapshot, _dt);
            var transactionId = Guid.NewGuid();
            await _transactions.AddAsync(new PointTransaction(
                id: transactionId,
                tenantId: card.TenantId,
                loyaltyCardId: cardId,
                points: snapshot.WelcomeBonusPoints,
                type: TransactionType.BonusWelcome,
                description: "Bono de bienvenida al programa",
                createdAtUtc: now,
                bonusType: BonusType.Welcome,
                createdBy: operatorName), ct);
            await _pointLots.AddLotAsync(new PointLot(
                id: Guid.NewGuid(),
                tenantId: card.TenantId,
                loyaltyCardId: cardId,
                sourcePointTransactionId: transactionId,
                amount: snapshot.WelcomeBonusPoints,
                earnedAtUtc: now,
                expiresAtUtc: now.AddMonths(snapshot.PointsExpireAfterMonths),
                createdAtUtc: now), ct);

            var calculatedLevel = _levels.CalculateLevel(snapshot.WelcomeBonusPoints, tenantLevels);
            card.ApplyCalculatedLevel(calculatedLevel, _dt);
        }

        // 5. Bono al referidor
        if (referrerCard is not null && snapshot is not null && snapshot.ReferralBonusPoints > 0)
        {
            referrerCard.EarnPoints(snapshot.ReferralBonusPoints, TransactionType.BonusReferral, snapshot, _dt);
            _cards.Update(referrerCard);
            var transactionId = Guid.NewGuid();
            await _transactions.AddAsync(new PointTransaction(
                id: transactionId,
                tenantId: referrerCard.TenantId,
                loyaltyCardId: referrerCard.Id,
                points: snapshot.ReferralBonusPoints,
                type: TransactionType.BonusReferral,
                description: $"Referido nuevo: {command.FullName}",
                createdAtUtc: now,
                bonusType: BonusType.Referral,
                createdBy: operatorName), ct);
            await _pointLots.AddLotAsync(new PointLot(
                id: Guid.NewGuid(),
                tenantId: referrerCard.TenantId,
                loyaltyCardId: referrerCard.Id,
                sourcePointTransactionId: transactionId,
                amount: snapshot.ReferralBonusPoints,
                earnedAtUtc: now,
                expiresAtUtc: now.AddMonths(snapshot.PointsExpireAfterMonths),
                createdAtUtc: now), ct);

            var windowStart = now.AddMonths(-12);
            var rollingPoints = await _transactions.GetEligibleLevelPointsAsync(referrerCard.Id, windowStart, ct);
            if (_levels.IsEligibleForLevelProgress(TransactionType.BonusReferral))
                rollingPoints += snapshot.ReferralBonusPoints;

            var calculatedLevel = _levels.CalculateLevel(rollingPoints, tenantLevels);
            referrerCard.ApplyCalculatedLevel(calculatedLevel, _dt);
        }

        // 6. Commit transaccional
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (!string.IsNullOrWhiteSpace(normalizedPhone) && IsNormalizedPhoneUniqueViolation(ex))
        {
            return Result.Fail<RegisterCustomerResponse>(
                "Ya existe un cliente con ese telefono en el tenant actual.");
        }

        // 7. Generar y subir pase. Si falla, el cliente ya está creado — log y
        //    devolvemos URL vacía; podrá descargarlo después desde /api/customers/{serial}.
        string passUrl;
        try
        {
            var passBytes = await _passes.GeneratePassAsync(card, customer, ct);
            passUrl = await _storage.UploadPassAsync(serial, passBytes, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallo generando .pkpass para serial {Serial}", serial);
            passUrl = string.Empty;
        }

        return Result.Ok(new RegisterCustomerResponse(
            SerialNumber: serial,
            PassDownloadUrl: passUrl,
            CurrentPoints: card.CurrentPoints,
            Level: card.Level));
    }

    private static bool IsNormalizedPhoneUniqueViolation(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("IX_Customers_TenantId_NormalizedPhone", StringComparison.OrdinalIgnoreCase)
                || (current.Message.Contains("NormalizedPhone", StringComparison.OrdinalIgnoreCase)
                    && (current.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase)
                        || current.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase)
                        || current.Message.Contains("2601", StringComparison.Ordinal)
                        || current.Message.Contains("2627", StringComparison.Ordinal))))
            {
                return true;
            }
        }

        return false;
    }
}
