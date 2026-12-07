using System.Globalization;
using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Accounts;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace FinTrack.Web.Reconcile;

/// <summary>How the accounts compare with the buckets in one currency.</summary>
public enum ReconcileDifference
{
    /// <summary>The Api gave no difference (see the row's reason).</summary>
    None,

    /// <summary>The accounts hold more than the buckets account for.</summary>
    AccountsHoldMore,

    /// <summary>The accounts hold less than the buckets account for.</summary>
    AccountsHoldLess,

    /// <summary>The two agree.</summary>
    Settled,
}

/// <summary>A note under a currency's figures.</summary>
/// <param name="Severity">Warning (something to do) or info.</param>
/// <param name="Text">The whole sentence.</param>
public sealed record ReconcileNote(Severity Severity, string Text);

/// <summary>One account of a currency's row: its name, and its balance and day, or none.</summary>
/// <param name="Name">The account's name.</param>
/// <param name="Balance">The latest balance on or before the day, or <c>null</c>.</param>
/// <param name="ObservedOn">The day that balance was recorded for.</param>
public sealed record ReconcileAccountLine(string Name, Money? Balance, DateOnly? ObservedOn)
{
    /// <summary>Whether a balance is recorded; a line without one is marked "No balance".</summary>
    public bool HasBalance => Balance is not null;
}

/// <summary>
/// One currency's reconciliation as the page shows it. Every figure is the Api's; this class only totals the balances the Api listed
/// (the accounts' side, shown next to the buckets' side), words the notes and decides what is shown.
/// </summary>
/// <param name="dto">The Api's row.</param>
/// <param name="accounts">The owner's accounts by ID (archived ones included), to name the accounts of the row.</param>
/// <param name="asOf">The day of the reconciliation.</param>
public sealed class ReconciliationRow(ReconciliationDto dto, IReadOnlyDictionary<Guid, AccountDto> accounts, DateOnly asOf)
{
    /// <summary>The Api's reason when no account of the currency counts.</summary>
    public const string NoAccounts = "reconciliation.no_accounts";

    /// <summary>The Api's reason when an active account has no balance on or before the day.</summary>
    public const string BalanceMissing = "reconciliation.balance_missing";

    /// <summary>The currency of the row.</summary>
    public Currency Currency => dto.Currency;

    /// <summary>What the savings buckets hold, by the Api.</summary>
    public Money BucketsAvailable => dto.BucketsAvailable;

    /// <summary>The sum of the balances the Api listed, or <c>null</c> whenever the Api gives no difference: a partial total (or none) would read as a figure to compare.</summary>
    public Money? AccountsTotal => dto.Difference is null ? null : dto.Accounts.Aggregate(Money.Zero(dto.Currency), (sum, account) => account.Balance is { } balance ? sum + balance : sum);

    /// <summary>The Api's difference (accounts minus buckets), or <c>null</c> when it gave a reason instead.</summary>
    public Money? Difference => dto.Difference;

    /// <summary>The Api's reason why there is no difference, or <c>null</c>.</summary>
    public string? Reason => dto.Reason;

    /// <summary>How the accounts compare with the buckets.</summary>
    public ReconcileDifference Comparison => dto.Difference switch
    {
        null => ReconcileDifference.None,
        { Amount: > 0m } => ReconcileDifference.AccountsHoldMore,
        { Amount: < 0m } => ReconcileDifference.AccountsHoldLess,
        _ => ReconcileDifference.Settled,
    };

    /// <summary>The resource key of the label next to the difference, or <c>null</c> without one.</summary>
    public string? ComparisonKey => Comparison == ReconcileDifference.None ? null : "Reconcile.Difference." + Comparison;

    /// <summary>
    /// Whether the row is shown: not a currency with no account to compare with and nothing in its buckets (an empty <c>Unallocated</c>
    /// cannot be archived, so it would stay for ever, and there is nothing to compare).
    /// </summary>
    public bool IsVisible => !(dto.Reason == NoAccounts && dto.BucketsAvailable.Amount == 0m);

    /// <summary>Whether an account is missing its balance: "Record balances" is offered.</summary>
    public bool CanRecordBalances => dto.Reason == BalanceMissing;

    /// <summary>Whether the Api proposes an adjustment: "Resolve with an adjustment" is offered.</summary>
    public bool CanResolve => dto.ProposedAdjustment is not null;

    /// <summary>The address of the adjustment form for this row.</summary>
    public string ResolveHref => ReconcileLinks.Resolve(asOf, dto.Currency);

    /// <summary>The accounts of the row, as the Api listed them, with their names.</summary>
    public IReadOnlyList<ReconcileAccountLine> AccountLines(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return [.. dto.Accounts.Select(account => new ReconcileAccountLine(AccountRow.NameOf(accounts, account.AccountId, localizer), account.Balance, account.ObservedOn))];
    }

    /// <summary>The notes: why there is no difference (a warning when balances are missing), and that the balances are from different days.</summary>
    public IReadOnlyList<ReconcileNote> Notes(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        var notes = new List<ReconcileNote>();
        var date = asOf.ToString("d", culture);
        if (dto.Reason == BalanceMissing)
        {
            var missing = dto.Accounts.Where(account => account.Balance is null).ToList();
            notes.Add(new ReconcileNote(
                Severity.Warning,
                missing is [{ } only]
                    ? localizer["Reconcile.Note.BalanceMissing", AccountRow.NameOf(accounts, only.AccountId, localizer), date]
                    : localizer["Reconcile.Note.BalancesMissing", missing.Count, date]));
        }
        else if (dto.Reason == NoAccounts)
        {
            notes.Add(new ReconcileNote(Severity.Info, localizer["Reconcile.Note.NoAccounts", dto.Currency.Code]));
        }

        if (dto.MixedDates)
        {
            notes.Add(new ReconcileNote(Severity.Info, localizer["Reconcile.Note.MixedDates"]));
        }

        return notes;
    }
}

/// <summary>The reconciliation page's rows: one per currency worth showing.</summary>
public static class ReconciliationView
{
    /// <summary>The rows to show for <paramref name="answer"/>, in the Api's order (by currency code), without the hidden ones.</summary>
    public static IReadOnlyList<ReconciliationRow> Rows(IReadOnlyList<ReconciliationDto> answer, IReadOnlyList<AccountDto> accounts, DateOnly asOf)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(accounts);

        var byId = accounts.ToDictionary(account => account.Id);
        return [.. answer.Select(row => new ReconciliationRow(row, byId, asOf)).Where(row => row.IsVisible)];
    }
}
