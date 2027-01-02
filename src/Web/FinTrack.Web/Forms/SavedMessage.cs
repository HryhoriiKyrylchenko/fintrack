using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Buckets;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Loans;
using FinTrack.Web.Resources;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace FinTrack.Web.Forms;

/// <summary>
/// The message after a save (plan 2c E20): what was saved, how much and where, and how long it stays. The one place that gives a
/// message a button. The texts are plain text: MudBlazor shows a string message as text, so a name cannot add markup.
/// </summary>
public static class SavedMessage
{
    /// <summary>How long a message without a button stays, in milliseconds.</summary>
    public const int Duration = 5_000;

    /// <summary>How long a message with a button stays, in milliseconds.</summary>
    public const int DurationWithButton = 10_000;

    /// <summary>The message of the entry <paramref name="draft"/>; <paramref name="buckets"/> names a repaid loan's lender.</summary>
    public static string Of(
        EntryDraft draft, IReadOnlyDictionary<Guid, BucketDto> buckets, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(buckets);
        ArgumentNullException.ThrowIfNull(localizer);

        string Name(EntryTarget target) => BucketNames.Display(target.Name, target.Currency, localizer);
        string Amount(Money money) => MoneyFormatter.Format(money, culture);

        return draft.Kind switch
        {
            EntryKind.Transfer => localizer["Saved.Transfer", Amount(draft.FromAmount!), Name(draft.From!), Name(draft.To!)],
            EntryKind.Borrow => localizer["Saved.Borrow", Amount(draft.Amount!), Name(draft.From!)],
            EntryKind.Repay => localizer["Saved.Repay", Amount(draft.Amount!), new LoanRow(draft.Loan!, buckets).LenderName(localizer)],
            EntryKind.Adjust => localizer[
                "Saved.Adjust",
                MoneyFormatter.Format(draft.Direction == AdjustmentDirection.Decrease ? -draft.Amount! : draft.Amount!, culture, MoneySign.Always),
                Name(draft.Target!)],
            EntryKind.Deposit when draft.Raise is { } raise => localizer["Saved.Deposit.Raised", Amount(draft.Amount!), Name(draft.Target!), Amount(raise.Limit)],
            _ => localizer["Saved." + draft.Kind, Amount(draft.Amount!), Name(draft.Target!)],
        };
    }

    /// <summary>The message of an allocation that took <paramref name="amount"/> in <paramref name="lines"/> lines.</summary>
    public static string OfAllocation(Money amount, int lines, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var money = MoneyFormatter.Format(amount, culture);
        return lines == 1 ? localizer["Saved.Allocation.One", money] : localizer["Saved.Allocation", money, lines];
    }

    /// <summary>The message of <paramref name="accounts"/> balances recorded for <paramref name="day"/>.</summary>
    public static string OfBalances(int accounts, DateOnly day, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var date = day.ToString("d", culture);
        return accounts == 1 ? localizer["Saved.Balances.One", date] : localizer["Saved.Balances", accounts, date];
    }

    /// <summary>Shows <paramref name="message"/>, with <paramref name="button"/> if there is one.</summary>
    public static void Show(ISnackbar snackbar, NavigationManager navigation, string message, SavedButton? button)
    {
        ArgumentNullException.ThrowIfNull(snackbar);
        ArgumentNullException.ThrowIfNull(navigation);
        snackbar.Add(message, Severity.Success, options => Configure(options, navigation, button));
    }

    /// <summary>
    /// A message closes by itself, also one with a button (MudBlazor would keep that one until it is closed). Two equal messages
    /// both show, so a second entry like the first is confirmed too.
    /// </summary>
    public static void Configure(SnackbarOptions options, NavigationManager navigation, SavedButton? button)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(navigation);

        options.RequireInteraction = false;
        options.DuplicatesBehavior = SnackbarDuplicatesBehavior.Allow;
        options.VisibleStateDuration = button is null ? Duration : DurationWithButton;
        if (button is not null)
        {
            options.Action = button.Text;
            options.ActionColor = Color.Inherit;
            options.OnClick = _ =>
            {
                navigation.NavigateTo(button.Href);
                return Task.CompletedTask;
            };
        }
    }
}
