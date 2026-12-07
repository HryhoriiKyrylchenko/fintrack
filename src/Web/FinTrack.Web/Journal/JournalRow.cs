using System.Globalization;
using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Accounts;
using FinTrack.Web.Api;
using FinTrack.Web.Buckets;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Plans;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Journal;

/// <summary>
/// One journal entry as the Journal screen reads it (plan 1a step 17): its type, the buckets it touches by name,
/// its amount with the direction the type gives it, and whether the owner may reverse it.
/// </summary>
/// <param name="entry">The entry.</param>
/// <param name="buckets">Every bucket of the owner by ID, archived ones included, to name the buckets.</param>
/// <param name="loaded">The entries loaded so far by ID, to name what a reversal cancels when it is among them.</param>
/// <param name="accounts">Every account of the owner by ID, archived ones included, to name the account of a recorded balance.</param>
public sealed class JournalRow(
    JournalEntryDto entry,
    IReadOnlyDictionary<Guid, BucketDto> buckets,
    IReadOnlyDictionary<Guid, JournalEntryDto> loaded,
    IReadOnlyDictionary<Guid, AccountDto> accounts)
{
    /// <summary>The entry.</summary>
    public JournalEntryDto Entry { get; } = entry ?? throw new ArgumentNullException(nameof(entry));

    /// <summary>The resource key of the entry's type.</summary>
    public string TypeKey => TypeKeyOf(Entry.Type);

    /// <summary>Whether a reversal cancels this entry: it counts as if it never happened.</summary>
    public bool IsReversed => Entry.ReversedBy is not null;

    /// <summary>Whether this entry is a reversal; it moves no money itself.</summary>
    public bool IsReversal => Entry.Type == JournalEntryType.Reversal;

    /// <summary>
    /// The amount of an opening balance, deposit, spend or adjustment with its direction: money in is positive, a spend
    /// and an adjustment down are negative. <c>null</c> for a transfer (two amounts), a borrow and a repayment (money
    /// moved, see <see cref="MovedAmount"/>) and a reversal (none).
    /// </summary>
    public Money? SignedAmount => Entry switch
    {
        { Type: JournalEntryType.Spend, Amount: { } amount } => -amount,
        { Type: JournalEntryType.Adjustment, Direction: AdjustmentDirection.Decrease, Amount: { } amount } => -amount,
        { Type: JournalEntryType.OpeningBalance or JournalEntryType.Deposit or JournalEntryType.Adjustment, Amount: { } amount } => amount,
        _ => null,
    };

    /// <summary>The amount a borrow or a repayment moved from one side to the other, without a sign; <c>null</c> for other types.</summary>
    public Money? MovedAmount => Entry.Type is JournalEntryType.Borrow or JournalEntryType.Repayment ? Entry.Amount : null;

    /// <summary>What left the source of a transfer, fee included.</summary>
    public Money? FromAmount => Entry.FromAmount;

    /// <summary>What arrived at the destination of a transfer.</summary>
    public Money? ToAmount => Entry.ToAmount;

    /// <summary>
    /// Whether the owner may reverse the entry: not a reversal, not reversed already, and touching no archived
    /// bucket (an archived bucket's balance never changes again; the server refuses with <c>bucket.archived</c>); a recorded balance only
    /// while its account is active (<c>account.archived</c>). The server still checks that no savings bucket would go below zero.
    /// </summary>
    public bool CanReverse =>
        !IsReversal && !IsReversed && BucketIds().All(id => buckets.TryGetValue(id, out var bucket) && bucket.Status == BucketStatus.Active)
        && (!IsBalance || (Entry.AccountId is { } accountId && accounts.TryGetValue(accountId, out var account) && account.Status == AccountStatus.Active));

    /// <summary>The line under the type: the bucket, "from → to", or what a reversal cancels.</summary>
    public string Describe(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        return Entry.Type switch
        {
            JournalEntryType.Transfer => localizer["Journal.TransferLine", Name(Entry.FromBucketId, localizer), Name(Entry.ToBucketId, localizer)],
            JournalEntryType.Borrow or JournalEntryType.Repayment => localizer["Journal.TransferLine", Side(Entry.FromBucketId, localizer), Side(Entry.ToBucketId, localizer)],
            JournalEntryType.Reversal => Entry.ReversedEntryId is { } cancelled && loaded.TryGetValue(cancelled, out var reversed)
                ? localizer["Journal.Cancels", localizer[ArticleKeyOf(reversed.Type)], reversed.OccurredOn.ToString("d", culture), new JournalRow(reversed, buckets, loaded, accounts).Place(localizer)]
                : localizer["Journal.CancelsEarlier"],
            JournalEntryType.BalanceObserved => BalanceLine(localizer, culture),
            _ when IsDefinition => DefinitionLine(localizer, culture),
            _ => Name(Entry.BucketId, localizer),
        };
    }

    /// <summary>The question of the reversal dialog, naming the entry, its amount, its buckets and its date (DESIGN 9).</summary>
    public string ReversalTitle(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        var date = Entry.OccurredOn.ToString("d", culture);
        var article = localizer[ArticleKeyOf(Entry.Type)];

        if (IsBalance && Entry.Amount is { } balance)
        {
            return localizer["Journal.ReverseBalanceTitle", date, AccountRow.NameOf(accounts, Entry.AccountId, localizer), MoneyFormatter.Format(balance, culture)];
        }

        // A definition or a recorded balance has no money that moved; its line carries its values. Never format an amount the entry does not have.
        if (MovesNoMoney || (Entry.Type == JournalEntryType.Transfer ? Entry.FromAmount is null : Entry.Amount is null))
        {
            return localizer["Journal.ReverseDefinitionTitle", article, date, Describe(localizer, culture)];
        }

        return Entry.Type == JournalEntryType.Transfer
            ? localizer["Journal.ReverseTransferTitle", MoneyFormatter.Format(Entry.FromAmount!, culture), Name(Entry.FromBucketId, localizer), Name(Entry.ToBucketId, localizer), date]
            : localizer["Journal.ReverseTitle", article, MoneyFormatter.Format(Entry.Amount!, culture), Place(localizer), date];
    }

    /// <summary>
    /// Whether the entry is a definition (plan, limit or repayment plan): it moves no money, so the Amount column stays empty, a
    /// "No money moved" label shows and its values are in its line.
    /// </summary>
    public bool IsDefinition => IsDefinitionType(Entry.Type);

    /// <summary>Whether the entry is a recorded balance of an account (plan 2 step 5): it moves no money, and its balance is in its line.</summary>
    public bool IsBalance => Entry.Type == JournalEntryType.BalanceObserved;

    /// <summary>
    /// Whether the entry moves no money: a definition or a recorded balance. The Amount column stays empty, the "No money moved" label shows,
    /// a reversed one has its line struck through, and the switch hides it.
    /// </summary>
    public bool MovesNoMoney => IsDefinition || IsBalance;

    /// <summary>Whether this is a reversal of an entry that moves no money and is among the loaded entries (the switch hides it with that entry).</summary>
    public bool CancelsLoadedNoMoneyEntry => IsReversal && Entry.ReversedEntryId is { } id && loaded.TryGetValue(id, out var cancelled) && MovesNoMoneyType(cancelled.Type);

    /// <summary>Whether the line is struck through: a reversed entry that moves no money has no amount to strike.</summary>
    public bool IsLineStruck => IsReversed && MovesNoMoney;

    /// <summary>The route of the plan a deposit or transfer counts towards, or <c>null</c>.</summary>
    public string? PlanHref => Entry.Type is JournalEntryType.Deposit or JournalEntryType.Transfer && Entry.PlanId is { } plan ? $"plans/{plan:D}" : null;

    /// <summary>The reversal dialog's form for this entry, dated <paramref name="today"/>.</summary>
    public ReversalForm NewReversalForm(DateOnly today) => new(Entry.Id, today, IsDefinition, IsBalance);

    /// <summary>Whether entries of <paramref name="type"/> are definitions (no money moves).</summary>
    public static bool IsDefinitionType(JournalEntryType type) => type is
        JournalEntryType.PlanCreated or JournalEntryType.PlanAmountChanged or JournalEntryType.PlanEndChanged
        or JournalEntryType.PlanPaused or JournalEntryType.PlanPauseChanged or JournalEntryType.ShortfallWaived
        or JournalEntryType.LimitChanged or JournalEntryType.RepaymentPlanChanged;

    /// <summary>Whether entries of <paramref name="type"/> move no money: the definitions and a recorded balance.</summary>
    public static bool MovesNoMoneyType(JournalEntryType type) => IsDefinitionType(type) || type == JournalEntryType.BalanceObserved;

    /// <summary>The rows to show: all of them, or without the entries that move no money when the switch is off; the order is kept.</summary>
    public static IReadOnlyList<JournalRow> Visible(IReadOnlyList<JournalRow> rows, bool showDefinitions)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return showDefinitions ? rows : [.. rows.Where(row => !row.MovesNoMoney && !row.CancelsLoadedNoMoneyEntry)];
    }

    /// <summary>Whether there are rows but the switch hides every one of them.</summary>
    public static bool AllHidden(IReadOnlyList<JournalRow> rows, bool showDefinitions) =>
        rows.Count > 0 && Visible(rows, showDefinitions).Count == 0;

    /// <summary>The accessible name of the "Towards a plan" link: which entry it belongs to (its date and line).</summary>
    public string PlanLinkLabel(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer["Journal.TowardsPlanNamed", Entry.OccurredOn.ToString("d", culture), Describe(localizer, culture)];
    }

    /// <summary>The resource key of a type's name.</summary>
    public static string TypeKeyOf(JournalEntryType type) => "Journal.Type." + type;

    // The type in a sentence ("the deposit").
    private static string ArticleKeyOf(JournalEntryType type) => "Journal.TheType." + type;

    // "in Cushion" for money in and an adjustment, "from Cushion" for a spend, "from Cushion to Holiday" for a transfer, a borrow
    // and a repayment ("Outside the app" for a missing side).
    private string Place(IStringLocalizer<SharedResource> localizer) => Entry.Type switch
    {
        JournalEntryType.Spend => localizer["Journal.FromBucket", Name(Entry.BucketId, localizer)],
        JournalEntryType.Transfer => localizer["Journal.FromTo", Name(Entry.FromBucketId, localizer), Name(Entry.ToBucketId, localizer)],
        JournalEntryType.Borrow or JournalEntryType.Repayment => localizer["Journal.FromTo", Side(Entry.FromBucketId, localizer), Side(Entry.ToBucketId, localizer)],
        JournalEntryType.RepaymentPlanChanged => localizer["Journal.ForLoanFrom", Name(Entry.BucketId, localizer)],
        JournalEntryType.BalanceObserved => localizer["Journal.ForAccount", AccountRow.NameOf(accounts, Entry.AccountId, localizer)],
        _ => localizer["Journal.InBucket", Name(Entry.BucketId, localizer)],
    };

    // One template per definition type; a missing value (never sent by the Api) leaves just the bucket.
    private string DefinitionLine(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var bucket = Name(Entry.BucketId, localizer);
        string Format(Money? amount) => MoneyFormatter.Format(amount!, culture);

        return Entry switch
        {
            { Type: JournalEntryType.PlanCreated, Amount: not null, FromMonth: { } from } =>
                localizer["Journal.Line.PlanCreated", bucket, Format(Entry.Amount), Months(from, Entry.ToMonth, localizer, culture)],
            { Type: JournalEntryType.PlanAmountChanged, Amount: not null, FromMonth: { } from } =>
                localizer["Journal.Line.PlanAmountChanged", bucket, Format(Entry.Amount), MonthText.Format(from, culture)],
            { Type: JournalEntryType.PlanEndChanged, ToMonth: { } to } => localizer["Journal.Line.PlanEnd", bucket, MonthText.Format(to, culture)],
            { Type: JournalEntryType.PlanEndChanged } => localizer["Journal.Line.PlanNoEnd", bucket],
            { Type: JournalEntryType.PlanPaused or JournalEntryType.PlanPauseChanged, FromMonth: { } from, PauseMode: { } mode } =>
                localizer["Journal.Line.Pause", bucket, PlanPauses.Describe(new PlanPauseDto(Entry.PauseId ?? Guid.Empty, from, Entry.ToMonth, mode), localizer, culture)],
            { Type: JournalEntryType.ShortfallWaived, Amount: not null } => localizer["Journal.Line.ShortfallWaived", bucket, Format(Entry.Amount)],
            { Type: JournalEntryType.LimitChanged, Limit: not null } => localizer["Journal.Line.LimitSet", bucket, Format(Entry.Limit)],
            { Type: JournalEntryType.LimitChanged } => localizer["Journal.Line.LimitRemoved", bucket],
            { Type: JournalEntryType.RepaymentPlanChanged, Amount: not null, FromMonth: { } from } =>
                localizer["Journal.Line.RepaymentPlan", bucket, Format(Entry.Amount), MonthText.Format(from, culture)],
            _ => bucket,
        };
    }

    // "Main account: balance PLN 100.00"; without a balance (never sent by the Api) just the account.
    private string BalanceLine(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var account = AccountRow.NameOf(accounts, Entry.AccountId, localizer);
        return Entry.Amount is { } balance ? localizer["Journal.Line.BalanceObserved", account, MoneyFormatter.Format(balance, culture)] : account;
    }

    // The months a plan accrues in, in the words of the Plans screen.
    private static string Months(YearMonth from, YearMonth? to, IStringLocalizer<SharedResource> localizer, CultureInfo culture) =>
        to is { } last
            ? localizer["Plans.Months", MonthText.Format(from, culture), MonthText.Format(last, culture)]
            : localizer["Plans.Months.NoEnd", MonthText.Format(from, culture)];

    // A side of a borrow or a repayment: a bucket, or outside the app when the Api names none (plan 1b B18).
    private string Side(Guid? bucketId, IStringLocalizer<SharedResource> localizer) =>
        bucketId is null ? localizer["Loans.Outside"] : Name(bucketId, localizer);

    private IEnumerable<Guid> BucketIds() =>
        new[] { Entry.BucketId, Entry.FromBucketId, Entry.ToBucketId }.OfType<Guid>();

    private string Name(Guid? bucketId, IStringLocalizer<SharedResource> localizer) =>
        bucketId is { } id && buckets.TryGetValue(id, out var bucket)
            ? BucketNames.Display(bucket, localizer)
            : localizer["Journal.UnknownBucket"];
}

/// <summary>The Journal screen's filters (plan 1a step 17): a bucket and a period, each optional; a loan for its history (plan 1b step 7) and a plan (step 16).</summary>
/// <param name="BucketId">Only entries that touch this bucket.</param>
/// <param name="From">Only entries on or after this day.</param>
/// <param name="To">Only entries on or before this day.</param>
/// <param name="LoanId">Only the loan's borrow, its repayments and reversals of them.</param>
/// <param name="PlanId">Only the plan's entries and the contributions linked to it.</param>
public sealed record JournalFilter(Guid? BucketId, DateOnly? From, DateOnly? To, Guid? LoanId = null, Guid? PlanId = null)
{
    /// <summary>The period ends before it starts.</summary>
    public const string PeriodInvalid = "input.period_invalid";

    /// <summary>No filter: every entry.</summary>
    public static JournalFilter None { get; } = new(null, null, null);

    /// <summary>Whether any filter is set.</summary>
    public bool IsActive => BucketId is not null || From is not null || To is not null || LoanId is not null || PlanId is not null;

    /// <summary>Why the period cannot be asked for, or <c>null</c>.</summary>
    public ErrorInfo? PeriodError => From is { } from && To is { } to && from > to ? ErrorInfo.From(AppError.Validation(PeriodInvalid)) : null;

    /// <summary>The route of the Journal with this filter's bucket, plan and loan in the address (the period is not part of it).</summary>
    public string Href
    {
        get
        {
            var parts = new List<string>();
            if (BucketId is { } bucketId)
            {
                parts.Add($"bucketId={bucketId:D}");
            }

            if (PlanId is { } planId)
            {
                parts.Add($"planId={planId:D}");
            }

            if (LoanId is { } loanId)
            {
                parts.Add($"loanId={loanId:D}");
            }

            return parts.Count == 0 ? "journal" : "journal?" + string.Join('&', parts);
        }
    }

    /// <summary>The filter an address asks for: ids that are not ids are left out.</summary>
    public static JournalFilter FromQuery(string? bucketId, string? planId, string? loanId) =>
        new(ParseId(bucketId), null, null, ParseId(loanId), ParseId(planId));

    /// <summary>Whether <paramref name="other"/> has the same bucket, plan and loan (what the address holds), whatever its period.</summary>
    public bool HasSameLinksAs(JournalFilter other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return BucketId == other.BucketId && PlanId == other.PlanId && LoanId == other.LoanId;
    }

    /// <summary>The filter without its bucket when the owner has no such bucket (archived ones count as theirs).</summary>
    public JournalFilter KnownBucketOnly(IReadOnlyDictionary<Guid, BucketDto> buckets)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        return BucketId is { } id && !buckets.ContainsKey(id) ? this with { BucketId = null } : this;
    }

    private static Guid? ParseId(string? text) => Guid.TryParse(text, out var id) ? id : null;
}

/// <summary>
/// The reversal dialog's values: one version 7 ID per dialog (a double click writes one reversal), dated today in
/// the owner's time zone (a reversal's date is the day of the correction, ARCHITECTURE 4.2), and an optional note.
/// </summary>
/// <param name="reversedEntryId">The entry to cancel.</param>
/// <param name="today">Today in the owner's time zone.</param>
/// <param name="isDefinition">Whether the entry is a plan, limit or repayment-plan entry that moves no money: the dialog says so.</param>
/// <param name="isBalance">Whether the entry is a recorded balance of an account: the dialog says that no money moves, without the sentence about past months.</param>
public sealed class ReversalForm(Guid reversedEntryId, DateOnly today, bool isDefinition = false, bool isBalance = false)
{
    /// <summary>Whether the entry moves no money (a plan, limit or repayment-plan entry).</summary>
    public bool IsDefinition { get; } = isDefinition;

    /// <summary>Whether the entry is a recorded balance of an account.</summary>
    public bool IsBalance { get; } = isBalance;

    /// <summary>The resource key of the dialog's text: for a definition or a recorded balance it says that no money moves.</summary>
    public string TextKey => (IsBalance, IsDefinition) switch
    {
        (true, _) => "Journal.ReverseBalanceText",
        (_, true) => "Journal.ReverseDefinitionText",
        _ => "Journal.ReverseText",
    };

    /// <summary>The reversal's ID; the same for every submit of this dialog.</summary>
    public Guid Id { get; } = Guid.CreateVersion7();

    /// <summary>Why, as typed; empty is no note.</summary>
    public string? Note { get; set; }

    /// <summary>What is wrong with the note, or <c>null</c>.</summary>
    public ErrorInfo? NoteError =>
        !string.IsNullOrEmpty(Note) && !EntryFormModel.IsValidNote(Note) ? ErrorInfo.From(AppError.Validation(EntryFormModel.NoteInvalid)) : null;

    /// <summary>The request that writes the reversal.</summary>
    public ReverseEntryRequest ToRequest() => new(Id, reversedEntryId, today, string.IsNullOrEmpty(Note) ? null : Note, null);
}

/// <summary>The journal endpoints of the Api, through <see cref="ApiClient"/>.</summary>
public sealed class JournalClient(ApiClient api)
{
    /// <summary>Entries per page.</summary>
    public const int PageSize = 25;

    /// <summary>One page of the journal, newest first; <paramref name="cursor"/> is the previous page's, unchanged.</summary>
    public Task<ApiResult<JournalPageDto>> PageAsync(JournalFilter filter, string? cursor, CancellationToken cancellationToken) =>
        api.GetAsync<JournalPageDto>(PagePath(filter, cursor), cancellationToken);

    /// <summary>Writes a reversal; repeating the same request writes nothing.</summary>
    public Task<ApiResult> ReverseAsync(ReverseEntryRequest request, CancellationToken cancellationToken) =>
        api.PostAsync("v1/journal/reversals", request, cancellationToken);

    /// <summary>The route of a page: the filter's values in the Api's spelling, the page size and the cursor.</summary>
    public static string PagePath(JournalFilter filter, string? cursor)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var parts = new List<string>();
        if (filter.BucketId is { } bucketId)
        {
            parts.Add($"bucketId={bucketId:D}");
        }

        if (filter.LoanId is { } loanId)
        {
            parts.Add($"loanId={loanId:D}");
        }

        if (filter.PlanId is { } planId)
        {
            parts.Add($"planId={planId:D}");
        }

        if (filter.From is { } from)
        {
            parts.Add($"from={from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        if (filter.To is { } to)
        {
            parts.Add($"to={to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        parts.Add($"limit={PageSize.ToString(CultureInfo.InvariantCulture)}");
        if (cursor is not null)
        {
            parts.Add($"cursor={Uri.EscapeDataString(cursor)}");
        }

        return "v1/journal?" + string.Join('&', parts);
    }
}
