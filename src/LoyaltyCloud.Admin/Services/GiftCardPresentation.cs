using LoyaltyCloud.Application.GiftCards;
using LoyaltyCloud.Domain.Enums;

namespace LoyaltyCloud.Admin.Services;

internal static class GiftCardPresentation
{
    public const string FullRedemptionMessage = "Esta tarjeta debe canjearse por su saldo completo.";

    public static string StatusLabel(GiftCardStatus status) => status switch
    {
        GiftCardStatus.Active => "Activa",
        GiftCardStatus.FullyRedeemed => "Canjeada",
        GiftCardStatus.Expired => "Expirada",
        GiftCardStatus.Cancelled => "Cancelada",
        _ => "Estado desconocido"
    };

    public static bool CanRedeem(GiftCardDetailDto? detail, decimal amount, bool allowsPartial) =>
        detail?.Card is { Status: GiftCardStatus.Active } card
        && amount > 0 && amount <= card.CurrentBalance && decimal.Round(amount, 2) == amount
        && (allowsPartial || amount == card.CurrentBalance);

    public static string RedemptionConfirmation(decimal amount, GiftCardDto card) =>
        $"Canje realizado correctamente. Se utilizaron ${amount:N2} {card.Currency}. Saldo restante: ${card.CurrentBalance:N2} {card.Currency}.";
}
