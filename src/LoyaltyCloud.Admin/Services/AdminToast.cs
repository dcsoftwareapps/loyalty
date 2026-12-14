using Microsoft.JSInterop;

namespace LoyaltyCloud.Admin.Services;

public sealed class AdminToast(IJSRuntime js, ILogger<AdminToast> logger)
{
    public async ValueTask SuccessAsync(string message)
    {
        try
        {
            await using var module = await js.InvokeAsync<IJSObjectReference>("import", "./js/admin-toast.js");
            await module.InvokeVoidAsync("success", message);
        }
        catch (JSDisconnectedException) { }
        catch (JSException ex) { logger.LogWarning(ex, "Could not display the success notification."); }
    }
}
