using System.Globalization;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Web.Formatting;
using FinTrack.Web.Journal;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Accounts;

/// <summary>
/// The balances recorded for one account (plan 2 step 19, C22) as the Accounts tab shows them: the Api's order (newest first), each
/// row with its day, balance, note and group, a reversed one marked and struck through, and a reversal offered only on an effective
/// balance of an active account.
/// </summary>
public sealed class BalanceHistoryView
{
    private BalanceHistoryView(AccountDto account, IReadOnlyList<BalanceHistoryRow> rows)
    {
        Account = account;
        Rows = rows;
    }

    /// <summary>The account whose history this is.</summary>
    public AccountDto Account { get; }

    /// <summary>The rows, in the Api's order.</summary>
    public IReadOnlyList<BalanceHistoryRow> Rows { get; }

    /// <summary>Whether no balance was ever recorded for the account.</summary>
    public bool IsEmpty => Rows.Count == 0;

    /// <summary>The view of <paramref name="observations"/>, as the Api sent them, for <paramref name="account"/>.</summary>
    public static BalanceHistoryView From(AccountDto account, IReadOnlyList<BalanceObservationDto> observations)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(observations);

        return new BalanceHistoryView(account, [.. observations.Select(observation => new BalanceHistoryRow(account, observation))]);
    }
}

/// <summary>One recorded balance in an account's history.</summary>
/// <param name="Account">The account.</param>
/// <param name="Observation">The recorded balance, as the Api sends it.</param>
public sealed record BalanceHistoryRow(AccountDto Account, BalanceObservationDto Observation)
{
    /// <summary>Whether a reversal cancelled the balance: it counts as if it was never recorded.</summary>
    public bool IsReversed => Observation.ReversedBy is not null;

    /// <summary>Whether the balance was recorded together with other accounts' balances in one sitting.</summary>
    public bool HasGroup => Observation.GroupId is not null;

    /// <summary>
    /// Whether the owner may reverse the balance: not reversed already, and its account active (the server refuses with
    /// <c>account.archived</c> and <c>entry.already_reversed</c>).
    /// </summary>
    public bool CanReverse => !IsReversed && Account.Status == AccountStatus.Active;

    /// <summary>The note, or <c>null</c> when none.</summary>
    public string? Note => string.IsNullOrEmpty(Observation.Note) ? null : Observation.Note;

    /// <summary>The day the balance was read, in the current culture.</summary>
    public string DateText(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return Observation.ObservedOn.ToString("d", culture);
    }

    /// <summary>The balance, with its currency code.</summary>
    public string BalanceText(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return MoneyFormatter.Format(Observation.Balance, culture);
    }

    /// <summary>The question of the reversal dialog: the day, the account and the balance (DESIGN 9).</summary>
    public string ReversalTitle(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer["Journal.ReverseBalanceTitle", DateText(culture), Account.Name, BalanceText(culture)];
    }

    /// <summary>The accessible name of the reverse button: which balance it cancels.</summary>
    public string ReverseLabel(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer["Accounts.History.ReverseNamed", DateText(culture), BalanceText(culture)];
    }

    /// <summary>The reversal dialog's form (the Journal's), dated <paramref name="today"/>; it writes through the Accounts Api.</summary>
    public ReversalForm NewReversalForm(DateOnly today) => new(Observation.Id, today, isDefinition: false, isBalance: true);
}
