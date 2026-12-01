namespace LoyaltyCloud.Infrastructure.Services.GoogleWallet;

internal sealed class GoogleWalletTransientException(int statusCode, DateTime? retryAfterUtc)
    : Exception($"Google Wallet temporalmente no disponible (HTTP {statusCode}).")
{
    public DateTime? RetryAfterUtc { get; } = retryAfterUtc;
}
