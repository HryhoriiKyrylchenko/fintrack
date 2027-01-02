using FinTrack.Web.Reconcile;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Forms;

/// <summary>A message's button: its text and where it leads.</summary>
/// <param name="Text">The button's text.</param>
/// <param name="Href">The page it opens.</param>
public sealed record SavedButton(string Text, string Href);

/// <summary>What a form does after it saved (plan 2c E20).</summary>
/// <param name="GoTo">The page to show instead of the form (replacing it in the history), or <c>null</c> when the form stays open.</param>
/// <param name="Button">The button of the message, or <c>null</c> for none.</param>
public sealed record AfterSave(string? GoTo, SavedButton? Button)
{
    /// <summary>
    /// "Add entry" and "Allocate": back to where the form was opened; with "Confirm and add another" it stays open, and the
    /// message offers the Overview.
    /// </summary>
    public static AfterSave Of(string? from, bool addAnother, IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return addAnother
            ? new AfterSave(null, new SavedButton(localizer["Saved.Overview"], ReturnAddress.Overview))
            : new AfterSave(ReturnAddress.Of(from), null);
    }

    /// <summary>
    /// "Record balances": back to the reconciliation it was opened from; otherwise to the Accounts tab, where the message offers
    /// the reconciliation of <paramref name="day"/>.
    /// </summary>
    public static AfterSave OfBalances(string? from, DateOnly day, IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var goTo = ReturnAddress.OfBalances(from);
        return new AfterSave(goTo, ReturnAddress.IsReconcile(goTo) ? null : new SavedButton(localizer["Saved.Reconcile"], ReconcileLinks.Reconcile(day)));
    }
}
