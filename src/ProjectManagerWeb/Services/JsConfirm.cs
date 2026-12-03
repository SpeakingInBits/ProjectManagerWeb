using Microsoft.JSInterop;

namespace ProjectManagerWeb.Services;

public static class JsConfirm
{
    /// <summary>
    /// Shows the browser's confirm() dialog. Returns false if the circuit has gone away,
    /// so a lost connection never counts as "yes".
    /// </summary>
    public static async Task<bool> ConfirmAsync(this IJSRuntime js, string message)
    {
        try
        {
            return await js.InvokeAsync<bool>("confirm", message);
        }
        catch (JSDisconnectedException)
        {
            return false;
        }
        catch (TaskCanceledException)
        {
            return false;
        }
    }
}
