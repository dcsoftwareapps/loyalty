using System.Security.Cryptography;
using System.Text;

namespace LoyaltyCloud.Application.Notifications.Custom;

public static class TargetedAudienceFingerprint
{
    public static string Compute(IEnumerable<CustomNotificationAudienceRecipientDto> recipients)
    {
        var rows = recipients.OrderBy(x => x.LoyaltyCardId)
            .Select(x => $"{x.CustomerId:N}:{x.LoyaltyCardId:N}:{(x.DeviceRegistrationCount > 0 ? 1 : 0)}:{(x.GoogleWalletCount > 0 ? 1 : 0)}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", rows))));
    }
}
