using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Common.Extensions;
using LoyaltyCloud.Common.Results;
using LoyaltyCloud.Common.Services;
using LoyaltyCloud.Domain.Repositories;
using LoyaltyCloud.Domain.ValueObjects;
using MediatR;

namespace LoyaltyCloud.Application.Points.Commands.AddPoints;

public sealed record PreviewPurchasePointsQuery(string SerialNumber, decimal PurchaseAmount)
    : IRequest<Result<PurchasePointsPreview>>;

public sealed record PurchasePointsPreview(int Points, int Multiplier, bool BirthdayApplied, string? CampaignName);

public sealed class PreviewPurchasePointsHandler(
    ILoyaltyCardRepository cards,
    ICustomerRepository customers,
    IProgramConfigRepository config,
    IPointCampaignSelector campaigns,
    ITenantContext tenant,
    IDateTimeProvider clock) : IRequestHandler<PreviewPurchasePointsQuery, Result<PurchasePointsPreview>>
{
    public async Task<Result<PurchasePointsPreview>> Handle(PreviewPurchasePointsQuery request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.SerialNumber) || request.SerialNumber.Length > 20
            || request.PurchaseAmount is <= 0 or >= 1_000_000)
            return Result.Fail<PurchasePointsPreview>("Ingresa un cliente y un monto de compra válidos.");

        var card = await cards.GetBySerialNumberAsync(request.SerialNumber, ct);
        if (card is null || card.TenantId != tenant.RequireTenantId() || !card.IsActive)
            return Result.Fail<PurchasePointsPreview>("No se encontró una tarjeta activa.");

        var customer = await customers.GetByIdAsync(card.CustomerId, ct);
        if (customer is null || !customer.IsActive)
            return Result.Fail<PurchasePointsPreview>("El cliente no está activo.");

        var snapshot = ProgramConfigSnapshot.FromEntries(await config.GetAllAsync(ct));
        var basePoints = snapshot.CalculatePointsForPurchase(request.PurchaseAmount);
        var now = clock.UtcNow;
        var campaign = await campaigns.SelectBestAsync(now, request.PurchaseAmount, card.Level, ct);
        var award = PurchasePointsRules.Select(basePoints, customer.DateOfBirth, now, snapshot.BirthdayMultiplier, campaign);
        return Result.Ok(new PurchasePointsPreview(award.Points, award.Multiplier, award.BirthdayApplied, award.Campaign?.Name));
    }
}

internal readonly record struct PurchasePointsRules(
    int Points, int Multiplier, bool BirthdayApplied, SelectedPointCampaign? Campaign)
{
    public static PurchasePointsRules Select(int basePoints, DateTime birthday, DateTime now,
        int configuredBirthdayMultiplier, SelectedPointCampaign? campaign)
    {
        var birthdayMultiplier = birthday.IsBirthMonth(now) ? configuredBirthdayMultiplier : 1;
        var campaignMultiplier = campaign?.Multiplier ?? 1;
        var multiplier = Math.Max(1, Math.Max(birthdayMultiplier, campaignMultiplier));
        return new(basePoints * multiplier, multiplier,
            birthdayMultiplier > campaignMultiplier && birthdayMultiplier > 1,
            campaignMultiplier >= birthdayMultiplier && campaignMultiplier > 1 ? campaign : null);
    }
}
