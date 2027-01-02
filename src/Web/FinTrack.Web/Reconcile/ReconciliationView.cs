using System.Globalization;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Accounts;
using FinTrack.Web.Buckets;
using FinTrack.Web.Forms;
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
/// One part of a currency's reconciliation as the page shows it (plan 2 C24): a group of linked buckets and accounts, or the rest. Every
/// figure is the Api's, except the accounts' side, which totals the listed balances as the currency's row does.
/// </summary>
/// <param name="IsRest">Whether this is the rest (what is in no group).</param>
/// <param name="Name">The part's buckets and accounts, by name.</param>
/// <param name="BucketsAvailable">What the part's buckets hold, by the Api.</param>
/// <param name="AccountsTotal">The sum of the part's listed balances, or <c>null</c> without a difference.</param>
/// <param name="Difference">The Api's difference of the part, or <c>null</c> when it gave a reason.</param>
/// <param name="Unbudgeted">The group's unbudgeted money; zero for the rest.</param>
/// <param name="ReasonText">Why there is no difference, in whole sentences, or <c>null</c>.</param>
/// <param name="CanRecordBalances">Whether an account of the part is missing its balance.</param>
/// <param name="ResolveHref">The address of the part's adjustment form, or <c>null</c> without a proposal.</param>
public sealed record ReconcilePart(
    bool IsRest,
    string Name,
    Money BucketsAvailable,
    Money? AccountsTotal,
    Money? Difference,
    Money Unbudgeted,
    string? ReasonText,
    bool CanRecordBalances,
    FormLink? ResolveHref)
{
    /// <summary>How the accounts compare with the buckets.</summary>
    public ReconcileDifference Comparison => ReconciliationRow.Compare(Difference);

    /// <summary>The resource key of the label next to the difference, or <c>null</c> without one.</summary>
    public string? ComparisonKey => ReconciliationRow.LabelKey(Comparison);

    /// <summary>Whether the part has unbudgeted money to show.</summary>
    public bool HasUnbudgeted => Unbudgeted.Amount != 0m;
}

/// <summary>
/// One currency's reconciliation as the page shows it. Every figure is the Api's; this class only totals the balances the Api listed
/// (the accounts' side, shown next to the buckets' side), words the notes and decides what is shown.
/// </summary>
/// <param name="dto">The Api's row.</param>
/// <param name="accounts">The owner's accounts by ID (archived ones included), to name the accounts of the row.</param>
/// <param name="buckets">The owner's buckets by ID (archived ones included), to name the buckets of the parts.</param>
/// <param name="asOf">The day of the reconciliation.</param>
public sealed class ReconciliationRow(
    ReconciliationDto dto,
    IReadOnlyDictionary<Guid, AccountDto> accounts,
    IReadOnlyDictionary<Guid, BucketDto> buckets,
    DateOnly asOf)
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
    public Money? AccountsTotal => dto.Difference is null ? null : Total(dto.Accounts);

    /// <summary>The Api's difference (accounts minus buckets), or <c>null</c> when it gave a reason instead.</summary>
    public Money? Difference => dto.Difference;

    /// <summary>The Api's reason why there is no difference, or <c>null</c>.</summary>
    public string? Reason => dto.Reason;

    /// <summary>How the accounts compare with the buckets.</summary>
    public ReconcileDifference Comparison => Compare(dto.Difference);

    /// <summary>The resource key of the label next to the difference, or <c>null</c> without one.</summary>
    public string? ComparisonKey => LabelKey(Comparison);

    /// <summary>The money no bucket accounts for and that is no error, by the Api.</summary>
    public Money Unbudgeted => dto.Unbudgeted;

    /// <summary>Whether the "Unbudgeted" line is shown.</summary>
    public bool HasUnbudgeted => dto.Unbudgeted.Amount != 0m;

    /// <summary>
    /// Whether the unbudgeted figure may be partial: a balance is missing that could add to it, of a spending account no bucket names or in a
    /// group with a spending account.
    /// </summary>
    public bool UnbudgetedIsPartial => HasUnbudgeted
        && (Unlinked().Any(account => account.Balance is null)
            || dto.Groups.Any(group => group.Reason == BalanceMissing
                && group.Accounts.Any(account => account.Purpose == ReconciliationAccountPurpose.Spending)));

    /// <summary>Whether the currency is split into groups and the rest.</summary>
    public bool HasGroups => dto.Groups.Count > 0;

    // The rest is a block of its own only beside groups, and not when it has no account and nothing in its buckets.
    private bool ShowsRest => HasGroups && !(dto.Rest.Accounts.Count == 0 && dto.Rest.BucketsAvailable.Amount == 0m);

    /// <summary>
    /// Whether the row is shown: not a currency with no account to compare with and nothing in its buckets (an empty <c>Unallocated</c>
    /// cannot be archived, so it would stay for ever, and there is nothing to compare).
    /// </summary>
    public bool IsVisible => !(dto.Reason == NoAccounts && dto.BucketsAvailable.Amount == 0m);

    /// <summary>
    /// Whether an account is missing its balance: "Record balances" is offered for the currency. With groups the parts offer it, and the
    /// currency only when a missing account is in none of them (an unlinked spending account).
    /// </summary>
    public bool CanRecordBalances =>
        dto.Reason == BalanceMissing && (!HasGroups || Unlinked().Any(account => account.Balance is null));

    /// <summary>Whether "Resolve with an adjustment" is offered for the currency: a proposal and no groups (with groups, the parts offer it).</summary>
    public bool CanResolve => !HasGroups && dto.ProposedAdjustment is not null;

    /// <summary>The address of the adjustment form for this row.</summary>
    public FormLink ResolveHref => ReconcileLinks.Resolve(asOf, dto.Currency);

    /// <summary>The accounts of the row, as the Api listed them, with their names.</summary>
    public IReadOnlyList<ReconcileAccountLine> AccountLines(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return [.. dto.Accounts.Select(account => new ReconcileAccountLine(AccountRow.NameOf(accounts, account.AccountId, localizer), account.Balance, account.ObservedOn))];
    }

    /// <summary>
    /// The notes: why there is no difference (a warning when balances are missing), the spending accounts no bucket names, and that the
    /// balances are from different days. With a rest block shown, that block says that the rest has no account.
    /// </summary>
    public IReadOnlyList<ReconcileNote> Notes(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        var notes = new List<ReconcileNote>();
        if (dto.Reason == BalanceMissing)
        {
            notes.Add(new ReconcileNote(Severity.Warning, MissingText(dto.Accounts, localizer, culture)));
        }
        else if (dto.Reason == NoAccounts && !ShowsRest)
        {
            notes.Add(new ReconcileNote(Severity.Info, NoAccountsText(localizer)));
        }

        notes.AddRange(Unlinked().Select(account =>
            new ReconcileNote(Severity.Info, localizer["Reconcile.Note.Unlinked", AccountRow.NameOf(accounts, account.AccountId, localizer)])));

        if (dto.MixedDates)
        {
            notes.Add(new ReconcileNote(Severity.Info, localizer["Reconcile.Note.MixedDates"]));
        }

        return notes;
    }

    /// <summary>The blocks under the totals: the groups in the Api's order, then the rest; none without groups.</summary>
    public IReadOnlyList<ReconcilePart> Parts(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        var parts = dto.Groups
            .Select(group => Part(
                false, group.BucketIds, group.Accounts, group.BucketsAvailable, group.Difference, group.Unbudgeted, group.Reason,
                group.ProposedAdjustment is null ? null : ReconcileLinks.Resolve(asOf, dto.Currency, group.BucketIds[0]), localizer, culture))
            .ToList();

        if (ShowsRest)
        {
            var rest = dto.Rest;
            parts.Add(Part(
                true, rest.BucketIds, rest.Accounts, rest.BucketsAvailable, rest.Difference, Money.Zero(dto.Currency), rest.Reason,
                dto.ProposedAdjustment is null ? null : ReconcileLinks.Resolve(asOf, dto.Currency), localizer, culture));
        }

        return parts;
    }

    internal static ReconcileDifference Compare(Money? difference) => difference switch
    {
        null => ReconcileDifference.None,
        { Amount: > 0m } => ReconcileDifference.AccountsHoldMore,
        { Amount: < 0m } => ReconcileDifference.AccountsHoldLess,
        _ => ReconcileDifference.Settled,
    };

    internal static string? LabelKey(ReconcileDifference comparison) =>
        comparison == ReconcileDifference.None ? null : "Reconcile.Difference." + comparison;

    internal static string BucketNamesOf(
        IReadOnlyList<Guid> bucketIds, IReadOnlyDictionary<Guid, BucketDto> buckets, IStringLocalizer<SharedResource> localizer) =>
        string.Join(", ", bucketIds.Select(id => buckets.TryGetValue(id, out var bucket)
            ? BucketNames.Display(bucket, localizer)
            : localizer["Reconcile.Part.UnknownBucket"].Value));

    private ReconcilePart Part(
        bool isRest,
        IReadOnlyList<Guid> bucketIds,
        IReadOnlyList<ReconciliationAccountDto> partAccounts,
        Money bucketsAvailable,
        Money? difference,
        Money unbudgeted,
        string? reason,
        FormLink? resolveHref,
        IStringLocalizer<SharedResource> localizer,
        CultureInfo culture)
    {
        var bucketNames = bucketIds.Count == 0
            ? localizer["Reconcile.Part.NoBucket"].Value
            : BucketNamesOf(bucketIds, buckets, localizer);
        var accountNames = partAccounts.Count == 0
            ? localizer["Reconcile.Part.NoAccount"].Value
            : string.Join(", ", partAccounts.Select(account => AccountRow.NameOf(accounts, account.AccountId, localizer)));
        var reasonText = reason switch
        {
            BalanceMissing => MissingText(partAccounts, localizer, culture),
            NoAccounts => NoAccountsText(localizer),
            _ => null,
        };

        return new ReconcilePart(
            isRest,
            localizer["Reconcile.Part.Name", bucketNames, accountNames],
            bucketsAvailable,
            difference is null ? null : Total(partAccounts),
            difference,
            unbudgeted,
            reasonText,
            reason == BalanceMissing,
            resolveHref);
    }

    // The counted accounts that are in no group and not in the rest: the spending accounts no counted bucket names.
    private IEnumerable<ReconciliationAccountDto> Unlinked()
    {
        var inParts = dto.Groups.SelectMany(group => group.Accounts).Concat(dto.Rest.Accounts).Select(account => account.AccountId).ToHashSet();
        return dto.Accounts.Where(account => !inParts.Contains(account.AccountId));
    }

    private Money Total(IReadOnlyList<ReconciliationAccountDto> listed) =>
        listed.Aggregate(Money.Zero(dto.Currency), (sum, account) => account.Balance is { } balance ? sum + balance : sum);

    private string MissingText(IReadOnlyList<ReconciliationAccountDto> listed, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var date = asOf.ToString("d", culture);
        var missing = listed.Where(account => account.Balance is null).ToList();
        return missing is [{ } only]
            ? localizer["Reconcile.Note.BalanceMissing", AccountRow.NameOf(accounts, only.AccountId, localizer), date]
            : localizer["Reconcile.Note.BalancesMissing", missing.Count, date];
    }

    // "No account at all" only when the currency has none; otherwise the buckets need home accounts.
    private string NoAccountsText(IStringLocalizer<SharedResource> localizer) =>
        localizer[dto.Accounts.Count == 0 ? "Reconcile.Note.NoAccounts" : "Reconcile.Note.NoHomeAccounts", dto.Currency.Code];
}

/// <summary>The reconciliation page's rows: one per currency worth showing.</summary>
public static class ReconciliationView
{
    /// <summary>The rows to show for <paramref name="answer"/>, in the Api's order (by currency code), without the hidden ones.</summary>
    public static IReadOnlyList<ReconciliationRow> Rows(
        IReadOnlyList<ReconciliationDto> answer, IReadOnlyList<AccountDto> accounts, IReadOnlyList<BucketDto> buckets, DateOnly asOf)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(buckets);

        var accountsById = accounts.ToDictionary(account => account.Id);
        var bucketsById = buckets.ToDictionary(bucket => bucket.Id);
        return [.. answer.Select(row => new ReconciliationRow(row, accountsById, bucketsById, asOf)).Where(row => row.IsVisible)];
    }
}
