using MudBlazor;

namespace IgniteWebUI.Components.Dialogs;

public static class ConfirmDialogExtensions
{
    /// <summary>Asks the user to confirm something, and returns true when they do.</summary>
    /// <param name="title">The question, for example "Delete My World?".</param>
    /// <param name="message">What happens, and whether it can be undone.</param>
    /// <param name="confirmText">The button that goes ahead. Use the action's own name instead of "OK" or "Yes".</param>
    /// <param name="destructive">True when it can't be undone, such as deleting. The button is then red.</param>
    public static async Task<bool> ConfirmAsync(
        this IDialogService dialogs, string title, string message, string confirmText, bool destructive = false, string cancelText = "Cancel")
    {
        var parameters = new DialogParameters<ConfirmDialog>
        {
            { d => d.Message, message },
            { d => d.ConfirmText, confirmText },
            { d => d.CancelText, cancelText },
            { d => d.Destructive, destructive }
        };
        var dialog = await dialogs.ShowAsync<ConfirmDialog>(title, parameters, new DialogOptions { MaxWidth = MaxWidth.ExtraSmall, FullWidth = true, CloseOnEscapeKey = true });
        return await dialog.Result is { Canceled: false };
    }
}
