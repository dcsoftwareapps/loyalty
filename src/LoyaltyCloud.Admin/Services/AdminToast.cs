using Microsoft.JSInterop;

namespace LoyaltyCloud.Admin.Services;

public sealed class AdminToast(IJSRuntime js, ILogger<AdminToast> logger)
{
    public async ValueTask SuccessAsync(string message)
    {
        try { await js.InvokeVoidAsync("loyaltyCloudToast.success", message); }
        catch (JSDisconnectedException) { }
        catch (JSException ex) { logger.LogWarning(ex, "Could not display the success notification."); }
    }
}
