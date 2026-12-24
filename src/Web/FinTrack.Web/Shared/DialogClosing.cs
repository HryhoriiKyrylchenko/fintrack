using MudBlazor;

namespace FinTrack.Web.Shared;

/// <summary>Keeps a dialog open while it saves (DESIGN 9): closed early, it could not tell the owner that the write was refused.</summary>
public static class DialogClosing
{
    /// <summary>
    /// Whether Escape and a click outside close the dialog. A dialog turns this off before it sends a write and on again after a failure;
    /// its buttons are disabled meanwhile.
    /// </summary>
    public static Task SetClosableAsync(this IMudDialogInstance dialog, bool closable)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        return dialog.SetOptionsAsync(dialog.Options with { CloseOnEscapeKey = closable, BackdropClick = closable });
    }
}
