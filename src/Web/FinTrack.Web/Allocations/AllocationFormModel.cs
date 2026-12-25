using System.Globalization;
using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Loans;
using FinTrack.Web.Plans;
using FinTrack.Web.Resources;

namespace FinTrack.Web.Allocations;

/// <summary>The names of the form's fields, for their messages.</summary>
public static class AllocationField
{
    /// <summary>Where the payment comes from.</summary>
    public const string Source = "source";

    /// <summary>The payment's amount.</summary>
    public const string Amount = "amount";

    /// <summary>The business date.</summary>
    public const string Date = "date";

    /// <summary>The note.</summary>
    public const string Note = "note";

    /// <summary>The lines as a whole (there must be one).</summary>
    public const string Lines = "lines";

    /// <summary>The field of the target of line number <paramref name="index"/> (from zero).</summary>
    public static string LineTarget(int index) => $"lines[{index.ToString(CultureInfo.InvariantCulture)}].target";

    /// <summary>The field of the amount of line number <paramref name="index"/> (from zero).</summary>
    public static string LineAmount(int index) => $"lines[{index.ToString(CultureInfo.InvariantCulture)}].amount";
}

/// <summary>One line of the form: a target and the amount it asks, as typed. The ID is made when the line is added and stays through edits.</summary>
/// <param name="id">The line's entry ID, a version 7 UUID.</param>
public sealed class AllocationLineInput(Guid id)
{
    /// <summary>The ID the line's entry will have; the same for every submit of its form.</summary>
    public Guid Id { get; } = id;

    /// <summary>The entry IDs of the shares of a line to all loans of a bucket; kept for the life of the line.</summary>
    public ShareEntryIds ShareIds { get; } = new();

    /// <summary>The <see cref="AllocationTarget.Key"/> of the target, or <c>null</c> for none yet.</summary>
    public string? TargetKey { get; set; }

    /// <summary>The amount as typed.</summary>
    public string? AmountText { get; set; }
}

/// <summary>
/// The entry IDs of the shares of one line to all loans of a bucket (plan 2 C13): one version 7 ID per loan, made the first time the
/// share is sent and kept after that, so a re-confirm after a refusal sends the same IDs and writes once.
/// </summary>
public sealed class ShareEntryIds
{
    private readonly Dictionary<Guid, Guid> ids = [];

    /// <summary>The entry ID of the share for <paramref name="loanId"/>; made on the first call.</summary>
    public Guid For(Guid loanId)
    {
        if (!ids.TryGetValue(loanId, out var id))
        {
            id = Guid.CreateVersion7();
            ids[loanId] = id;
        }

        return id;
    }
}

/// <summary>
/// The entry IDs of the lines the app adds itself (planned by priority, an answered tie, the preselected part): one version 7 ID per
/// target and form, so a double submit writes once. A new form, or the next allocation, has new ones.
/// </summary>
public sealed class PlannedEntryIds
{
    private readonly Dictionary<string, Guid> ids = new(StringComparer.Ordinal);

    /// <summary>The entry ID of the line to <paramref name="targetKey"/> (<see cref="AllocationTarget.Key"/>); made on the first call.</summary>
    public Guid For(string targetKey)
    {
        if (!ids.TryGetValue(targetKey, out var id))
        {
            id = Guid.CreateVersion7();
            ids[targetKey] = id;
        }

        return id;
    }
}

/// <summary>One checked line of a <see cref="AllocationDraft"/>.</summary>
/// <param name="Id">The line's entry ID.</param>
/// <param name="Target">What it pays.</param>
/// <param name="Amount">What it asks, in the payment's currency.</param>
/// <param name="ShareIds">For a line to all loans of a bucket, the line's entry IDs of its shares; otherwise <c>null</c>.</param>
public sealed record AllocationLineDraft(Guid Id, AllocationTarget Target, Money Amount, ShareEntryIds? ShareIds = null);

/// <summary>A checked allocation, ready to be previewed (plan 1b step 18, B16).</summary>
/// <param name="GroupId">The ID that groups every entry of the allocation; made once per form.</param>
/// <param name="Amount">The payment.</param>
/// <param name="Source">The bucket the money comes from, or <c>null</c> for new money from outside the app.</param>
/// <param name="OccurredOn">The business date.</param>
/// <param name="Note">The note, or <c>null</c>.</param>
/// <param name="Tags">The tags, possibly none.</param>
/// <param name="Lines">The lines in the order they are filled.</param>
public sealed record AllocationDraft(
    Guid GroupId,
    Money Amount,
    EntryTarget? Source,
    DateOnly OccurredOn,
    string? Note,
    IReadOnlyList<string> Tags,
    IReadOnlyList<AllocationLineDraft> Lines)
{
    /// <summary>Who chooses the lines: the owner (<c>Manual</c>), or the owner's fixed lines and then the Api by priority.</summary>
    public AllocationMode Mode { get; init; }

    /// <summary>Every target the payment's currency and source allow, as loaded when the draft was made; the Api's answer is read against them.</summary>
    public IReadOnlyList<AllocationTarget> Targets { get; init; } = [];

    /// <summary>The ID of the payment's currency's <c>Unallocated</c> bucket, when known: the Api may name it by its ID.</summary>
    public Guid? UnallocatedBucketId { get; init; }

    /// <summary>The entry IDs of the lines the app adds; kept for the life of the form.</summary>
    public PlannedEntryIds PlannedIds { get; init; } = new();

    /// <summary>The Api's preview request for the lines as asked.</summary>
    public PreviewAllocation ToPreviewRequest() =>
        AllocationRequests.Preview(Amount, Source, [.. Lines.Select(line => (line.Target, line.Amount))], Mode);
}

/// <summary>Builds the Api's allocation requests (the exact bodies the Api reads).</summary>
internal static class AllocationRequests
{
    public static PreviewAllocation Preview(
        Money amount, EntryTarget? source, IReadOnlyList<(AllocationTarget Target, Money Amount)> lines, AllocationMode mode = AllocationMode.Manual) =>
        new(
            amount,
            [.. lines.Select(line => new PreviewAllocationLine(line.Amount, line.Target.PlanId, line.Target.LoanId, line.Target.BucketId, line.Target.UnallocatedCurrency, line.Target.LoansOfBucketId))],
            source?.BucketId,
            source is { IsUnallocated: true } ? source.Currency : null,
            mode);

    public static Guid? FromBucketId(EntryTarget? source) => source?.BucketId;

    public static Currency? FromUnallocated(EntryTarget? source) => source is { IsUnallocated: true } ? source.Currency : null;
}

/// <summary>
/// The values of the "Allocate a payment" form (plan 1b step 18): where one payment comes from, its amount and date, and the lines that
/// say where it goes. The server's rules are checked before the preview is asked for, with the server's own codes where one exists
/// (<c>entry.date_in_future</c>, <c>money.amount_not_positive</c>, <c>allocation.duplicate_line</c> as a safety net) and <c>input.*</c>
/// codes otherwise. The lines need not add up to the payment: the Api's engine caps an excess and returns the rest as the remainder.
/// </summary>
/// <remarks>
/// <para>
/// The source is "outside the app" (new money; the currency is chosen), one of the owner's active buckets (any kind; the currency is
/// theirs) or <c>Unallocated</c> of a currency, offered only while the overview lists that bucket. Everything offered to a line is in the
/// payment's currency; a plan or loan only when its bucket or lender is not the source; a target already chosen in another line is not
/// offered again. A change of source or currency clears the targets no longer offered.
/// </para>
/// <para>
/// One version 7 ID per form for the group, the remainder's line and a raise, and one per line (made when it is added), all kept through
/// previews, refusals and re-confirms so that a double submit writes once; <see cref="StartAnother"/> renews them all.
/// </para>
/// </remarks>
public sealed class AllocationFormModel
{
    /// <summary>No source or no target chosen.</summary>
    public const string TargetRequired = EntryFormModel.TargetRequired;

    /// <summary>There is no line.</summary>
    public const string LinesRequired = "input.lines_required";

    /// <summary>The preview leaves a remainder and no choice was made for it.</summary>
    public const string RemainderRequired = "input.remainder_required";

    /// <summary>The key of "outside the app" as the source.</summary>
    public const string OutsideKey = EntryFormModel.OutsideKey;

    private const string DateInFuture = "entry.date_in_future";
    private const string DuplicateLine = "allocation.duplicate_line";

    private readonly CultureInfo culture;
    private readonly List<AllocationLineInput> lines = [];
    private readonly List<string> tags = [];
    private IReadOnlyList<BucketDto> activeBuckets;
    private IReadOnlyDictionary<Guid, BucketDto> bucketsById;
    private readonly Dictionary<Currency, Guid> unallocatedIds = [];
    private PlannedEntryIds plannedIds = new();
    private IReadOnlyList<PlanDto> plans;
    private IReadOnlyList<LoanDto> openLoans;
    private string? sourceKey;
    private Currency outsideCurrency;

    private AllocationFormModel(
        IReadOnlyList<BucketDto> activeBuckets,
        IReadOnlyDictionary<Guid, BucketDto> bucketsById,
        IReadOnlyList<EntryTarget> sources,
        IReadOnlyList<PlanDto> plans,
        IReadOnlyList<LoanDto> openLoans,
        Currency reportingCurrency,
        DateOnly today,
        CultureInfo culture)
    {
        this.activeBuckets = activeBuckets;
        this.bucketsById = bucketsById;
        Sources = sources;
        this.plans = plans;
        this.openLoans = openLoans;
        outsideCurrency = reportingCurrency;
        Today = today;
        OccurredOn = today;
        this.culture = culture;
        RenewIds();
        lines.Add(new AllocationLineInput(Guid.CreateVersion7()));
    }

    /// <summary>The ID that groups every entry of the allocation; the same for every submit of this form.</summary>
    public Guid GroupId { get; private set; }

    /// <summary>The ID of the line that carries the remainder, when the owner sends it somewhere.</summary>
    public Guid RemainderId { get; private set; }

    /// <summary>The ID of the limit change a raise would write.</summary>
    public Guid RaiseId { get; private set; }

    /// <summary>Today in the owner's time zone: the default date and the latest allowed.</summary>
    public DateOnly Today { get; }

    /// <summary>The buckets that can be the source besides "outside the app": the owner's active buckets, then <c>Unallocated</c> of each currency the overview lists.</summary>
    public IReadOnlyList<EntryTarget> Sources { get; private set; }

    /// <summary>The key of the source (<see cref="OutsideKey"/> or an <see cref="EntryTarget.Key"/>); a change clears the targets no longer offered.</summary>
    public string? SourceKey
    {
        get => sourceKey;
        set
        {
            sourceKey = value;
            ClearTargetsNotOffered();
        }
    }

    /// <summary>The currency of new money from outside the app; a change clears the targets no longer offered.</summary>
    public Currency OutsideCurrency
    {
        get => outsideCurrency;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            outsideCurrency = value;
            ClearTargetsNotOffered();
        }
    }

    /// <summary>The currencies offered for money from outside.</summary>
    public IReadOnlyList<Currency> OutsideCurrencies => EntryFormModel.Currencies;

    /// <summary>Whether the payment is new money from outside the app.</summary>
    public bool IsOutside => SourceKey == OutsideKey;

    /// <summary>The chosen source bucket; <c>null</c> for none and for outside the app.</summary>
    public EntryTarget? Source => SourceKey is null || IsOutside ? null : Sources.FirstOrDefault(target => target.Key == SourceKey);

    /// <summary>The payment's currency: the source bucket's, otherwise the one chosen for money from outside.</summary>
    public Currency Currency => Source?.Currency ?? OutsideCurrency;

    /// <summary>The amount as typed.</summary>
    public string? AmountText { get; set; }

    /// <summary>The business date.</summary>
    public DateOnly OccurredOn { get; set; }

    /// <summary>The note as typed; empty is no note.</summary>
    public string? Note { get; set; }

    /// <summary>The tags added so far.</summary>
    public IReadOnlyList<string> Tags => tags;

    /// <summary>The lines in the order they are filled.</summary>
    public IReadOnlyList<AllocationLineInput> Lines => lines;

    /// <summary>Whether another line can be added: at most <see cref="PreviewAllocation.MaxLines"/>.</summary>
    public bool CanAddLine => lines.Count < PreviewAllocation.MaxLines;

    /// <summary>The key of the choice made for the remainder (<see cref="AllocationRemainderChoice.Key"/>), or <c>null</c> for none; there is no default.</summary>
    public string? RemainderKey { get; set; }

    /// <summary>Whether the Api's preselected part of the remainder is taken (the ticked choice); ticked again after each new preview.</summary>
    public bool UsePreselected { get; set; } = true;

    /// <summary>
    /// A form with the owner's active buckets (<paramref name="buckets"/>, archived ones too so that loans and plans can be named), the
    /// buckets the overview lists (<paramref name="overviewBuckets"/>, for the <c>Unallocated</c> sources), and the plans and loans the
    /// Api lists. Only open loans are offered.
    /// </summary>
    public static AllocationFormModel Create(
        IReadOnlyList<BucketDto> buckets,
        IReadOnlyList<BucketSummaryDto> overviewBuckets,
        IReadOnlyList<PlanDto> plans,
        IReadOnlyList<LoanDto> loans,
        Currency reportingCurrency,
        DateOnly today,
        CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        ArgumentNullException.ThrowIfNull(overviewBuckets);
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(loans);
        ArgumentNullException.ThrowIfNull(reportingCurrency);
        ArgumentNullException.ThrowIfNull(culture);

        var active = ActiveOf(buckets);
        var model = new AllocationFormModel(active, buckets.ToDictionary(bucket => bucket.Id), SourcesOf(active, overviewBuckets), plans, OpenOf(loans), reportingCurrency, today, culture);
        model.RememberUnallocated(buckets.Where(bucket => bucket.SystemRole == BucketSystemRole.Unallocated).Select(bucket => (bucket.Currency, bucket.Id)));
        model.RememberUnallocated(overviewBuckets);
        return model;
    }

    /// <summary>
    /// The overview after a write changed it: <c>Unallocated</c> sources follow it. A chosen source that is no longer offered is dropped
    /// (and with it the targets that depended on it).
    /// </summary>
    public void ReplaceOverview(IReadOnlyList<BucketSummaryDto> overviewBuckets)
    {
        ArgumentNullException.ThrowIfNull(overviewBuckets);
        Sources = SourcesOf(activeBuckets, overviewBuckets);
        RememberUnallocated(overviewBuckets);
        if (SourceKey is not null && !IsOutside && Source is null)
        {
            SourceKey = null;
        }
    }

    /// <summary>
    /// Everything read again after an answer of the Api named something that was not loaded: buckets, the overview's sources, plans and
    /// loans. What the owner typed stays; a source or a target no longer offered is cleared.
    /// </summary>
    public void ReplaceAll(
        IReadOnlyList<BucketDto> buckets,
        IReadOnlyList<BucketSummaryDto> overviewBuckets,
        IReadOnlyList<PlanDto> newPlans,
        IReadOnlyList<LoanDto> newLoans)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        ArgumentNullException.ThrowIfNull(overviewBuckets);
        activeBuckets = ActiveOf(buckets);
        bucketsById = buckets.ToDictionary(bucket => bucket.Id);
        RememberUnallocated(buckets.Where(bucket => bucket.SystemRole == BucketSystemRole.Unallocated).Select(bucket => (bucket.Currency, bucket.Id)));

        // The plans and loans first: clearing a source that is gone already looks at them.
        ReplacePlansAndLoans(newPlans, newLoans);
        ReplaceOverview(overviewBuckets);
    }

    private static IReadOnlyList<BucketDto> ActiveOf(IReadOnlyList<BucketDto> buckets) =>
        [.. buckets.Where(bucket => bucket.SystemRole == BucketSystemRole.None && bucket.Status == BucketStatus.Active)];

    // Unallocated is created by the first money that reaches it, so a later overview may know one the bucket list did not.
    private void RememberUnallocated(IReadOnlyList<BucketSummaryDto> overviewBuckets) =>
        RememberUnallocated(overviewBuckets.Where(bucket => bucket.SystemRole == BucketSystemRole.Unallocated).Select(bucket => (bucket.Currency, bucket.Id)));

    private void RememberUnallocated(IEnumerable<(Currency Currency, Guid Id)> found)
    {
        foreach (var (currency, id) in found)
        {
            unallocatedIds[currency] = id;
        }
    }

    private static IReadOnlyList<EntryTarget> SourcesOf(IReadOnlyList<BucketDto> active, IReadOnlyList<BucketSummaryDto> overviewBuckets) =>
    [
        .. active.Select(EntryTarget.Of),
        .. overviewBuckets
            .Where(bucket => bucket.SystemRole == BucketSystemRole.Unallocated && bucket.Available.Amount != 0m)
            .Select(bucket => EntryTarget.UnallocatedOf(bucket.Currency)),
    ];

    /// <summary>The plans and loans after a write changed them, or after the Api no longer knew one; a target no longer offered is cleared.</summary>
    public void ReplacePlansAndLoans(IReadOnlyList<PlanDto> newPlans, IReadOnlyList<LoanDto> newLoans)
    {
        ArgumentNullException.ThrowIfNull(newPlans);
        ArgumentNullException.ThrowIfNull(newLoans);
        plans = newPlans;
        openLoans = OpenOf(newLoans);
        ClearLinesNotOffered();
        if (RemainderKey is { } key && key != AllocationRemainderChoice.LeaveKey && AllTargets.All(target => target.Key != key))
        {
            RemainderKey = null;
        }
    }

    /// <summary>
    /// Every target the payment's currency and source allow, whether or not another line already has it: plans (of an active bucket that
    /// is not the source), open loans (whose lender is not the source), the owner's other active buckets, then <c>Unallocated</c>
    /// unless it is the source.
    /// </summary>
    public IReadOnlyList<AllocationTarget> AllTargets
    {
        get
        {
            var currency = Currency;
            var sourceBucketId = Source?.BucketId;
            var sourceIsUnallocated = Source is { IsUnallocated: true };
            var offeredLoans = openLoans
                .Where(loan => loan.Principal.Currency == currency && loan.LenderBucketId != sourceBucketId)
                .Select(loan => new LoanRow(loan, bucketsById))
                .ToList();

            return
            [
                .. plans
                    .Where(plan => plan.Amount.Currency == currency && plan.BucketId != sourceBucketId && activeBuckets.Any(bucket => bucket.Id == plan.BucketId))
                    .Select(plan => AllocationTarget.ForPlan(new PlanRow(plan, bucketsById[plan.BucketId]))),
                .. activeBuckets
                    .Select(bucket => (Lender: bucket, Loans: offeredLoans.Where(loan => loan.Loan.LenderBucketId == bucket.Id).ToList()))
                    .Where(group => group.Loans.Count > 0)
                    .Select(group => AllocationTarget.ForLender(group.Lender, group.Loans)),
                .. offeredLoans.Select(AllocationTarget.ForLoan),
                .. activeBuckets
                    .Where(bucket => bucket.Currency == currency && bucket.Id != sourceBucketId)
                    .Select(AllocationTarget.ForBucket),
                .. sourceIsUnallocated ? Array.Empty<AllocationTarget>() : [AllocationTarget.ForUnallocated(currency)],
            ];
        }
    }

    /// <summary>What <paramref name="line"/> can choose: every target, except those another line has and those that conflict with them (a lender and its loans).</summary>
    public IReadOnlyList<AllocationTarget> OfferedFor(AllocationLineInput line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var others = lines.Where(other => !ReferenceEquals(other, line) && other.TargetKey is not null).Select(other => other.TargetKey!).ToHashSet(StringComparer.Ordinal);
        return [.. AllTargets.Where(target => !others.Contains(target.Key) && !target.ConflictKeys.Overlaps(others))];
    }

    /// <summary>The target <paramref name="line"/> has chosen; <c>null</c> for none or one that is not offered.</summary>
    public AllocationTarget? TargetOf(AllocationLineInput line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.TargetKey is null ? null : AllTargets.FirstOrDefault(target => target.Key == line.TargetKey);
    }

    /// <summary>Adds an empty line with its own ID; <c>false</c> when there are already <see cref="PreviewAllocation.MaxLines"/>.</summary>
    public bool AddLine()
    {
        if (!CanAddLine)
        {
            return false;
        }

        lines.Add(new AllocationLineInput(Guid.CreateVersion7()));
        return true;
    }

    /// <summary>Removes a line.</summary>
    public void RemoveLine(AllocationLineInput line) => lines.Remove(line);

    /// <summary>Adds a tag; returns why it cannot be added, or <c>null</c>.</summary>
    public ErrorInfo? AddTag(string? tag) => EntryFormModel.TryAddTag(tags, tag);

    /// <summary>Removes a tag.</summary>
    public void RemoveTag(string tag) => tags.Remove(tag);

    /// <summary>
    /// Starts the form from the Repay form's link (plan 1b B4): the source, the amount (an invariant decimal), the loan (the first line asks the
    /// whole amount) and the date. Anything that is not offered or not valid is ignored.
    /// </summary>
    public void Preselect(string? source, string? amount, string? loan, string? date, string? lender = null)
    {
        var chosenLoan = openLoans.FirstOrDefault(open => string.Equals(open.Id.ToString("D"), loan, StringComparison.OrdinalIgnoreCase));

        // A lender is taken only when it is active and has an open loan; an unreadable, unknown, archived or loan-less one is ignored.
        var chosenLender = chosenLoan is not null
            ? null
            : activeBuckets.FirstOrDefault(bucket => string.Equals(bucket.Id.ToString("D"), lender, StringComparison.OrdinalIgnoreCase)
                && openLoans.Any(open => open.LenderBucketId == bucket.Id));

        if (source == OutsideKey || (source is not null && Sources.Any(target => target.Key == source)))
        {
            SourceKey = source;
        }

        var currencyOfTarget = chosenLoan?.Principal.Currency ?? chosenLender?.Currency;
        if (IsOutside && currencyOfTarget is { } targetCurrency && EntryFormModel.Currencies.Contains(targetCurrency))
        {
            OutsideCurrency = targetCurrency;
        }

        string? amountText = null;
        if (decimal.TryParse(amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            && value > 0m
            && Money.Create(value, Currency) is { IsSuccess: true, Value: var money })
        {
            amountText = MoneyInput.Edit(money, culture);
            AmountText = amountText;
        }

        if (chosenLoan is not null && AllTargets.FirstOrDefault(target => target.LoanId == chosenLoan.Id) is { } target)
        {
            lines[0].TargetKey = target.Key;
            lines[0].AmountText = amountText;
        }
        else if (chosenLender is not null && AllTargets.FirstOrDefault(target => target.LoansOfBucketId == chosenLender.Id) is { } lenderTarget)
        {
            lines[0].TargetKey = lenderTarget.Key;
            lines[0].AmountText = amountText;
        }

        if (DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day <= Today)
        {
            OccurredOn = day;
        }
    }

    /// <summary>
    /// What is wrong, by field (<see cref="AllocationField"/>); empty when the preview can be asked for. In <c>Automatic</c> a wholly
    /// empty line (no target, no amount) is ignored and no line is needed; a half-filled one is an error under its own index.
    /// </summary>
    public IReadOnlyDictionary<string, ErrorInfo> Validate(AllocationMode mode = AllocationMode.Manual) => Build(mode).Errors;

    /// <summary>The allocation to preview, or <c>null</c> while something is wrong.</summary>
    public AllocationDraft? ToDraft(AllocationMode mode = AllocationMode.Manual) => Build(mode).Draft;

    /// <summary>
    /// The choices for the remainder of a preview of <paramref name="draft"/>: <c>Unallocated</c>, a bucket (one-time), a loan or a plan
    /// (a prepayment), only those that are not among the lines, so no line is ever added to; from a bucket source also leaving it there.
    /// With the <paramref name="preview"/>, its planned lines and the ticked preselection (<see cref="UsePreselected"/>) are not offered
    /// either; "leave it there" then means what is left after the ticked part.
    /// </summary>
    public IReadOnlyList<AllocationRemainderChoice> RemainderChoices(AllocationDraft draft, AllocationPreview? preview = null)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var used = draft.Lines.Select(line => line.Target.Key).ToHashSet(StringComparer.Ordinal);
        used.UnionWith(preview?.Rows.Select(row => row.Target.Key) ?? []);
        if (UsePreselected && preview?.Preselected is { } ticked)
        {
            used.Add(ticked.Target.Key);
        }

        // The draft's targets, not the form's: the fields can change while the preview is on its way.
        var free = draft.Targets
            .Where(target => target.Kind != AllocationTargetKind.LoansOfBucket && !used.Contains(target.Key) && !target.ConflictKeys.Overlaps(used))
            .ToList();
        IEnumerable<AllocationTarget> ordered =
        [
            .. free.Where(target => target.Kind == AllocationTargetKind.Unallocated),
            .. free.Where(target => target.Kind == AllocationTargetKind.Bucket),
            .. free.Where(target => target.Kind == AllocationTargetKind.Loan),
            .. free.Where(target => target.Kind == AllocationTargetKind.Plan),
        ];

        IReadOnlyList<AllocationRemainderChoice> choices =
        [
            .. ordered.Select(AllocationRemainderChoice.To),
            .. draft.Source is null ? Array.Empty<AllocationRemainderChoice>() : [AllocationRemainderChoice.Leave(draft.Source)],
        ];
        return choices;
    }

    /// <summary>The remainder choice made, or <c>null</c> for none or one that is not offered (now).</summary>
    public AllocationRemainderChoice? ChosenRemainder(AllocationDraft draft, AllocationPreview? preview = null) =>
        RemainderKey is null ? null : RemainderChoices(draft, preview).FirstOrDefault(choice => choice.Key == RemainderKey);

    /// <summary>After a new preview: ticks the preselection again and forgets a remainder choice that is no longer offered.</summary>
    public void KeepRemainderIfOffered(AllocationDraft draft, AllocationPreview? preview = null)
    {
        UsePreselected = true;
        if (ChosenRemainder(draft, preview) is null)
        {
            RemainderKey = null;
        }
    }

    /// <summary>Clears the form for the next allocation, with new IDs; keeps the source, the currency and the date.</summary>
    public void StartAnother()
    {
        RenewIds();
        AmountText = null;
        Note = null;
        tags.Clear();
        RemainderKey = null;
        UsePreselected = true;
        lines.Clear();
        lines.Add(new AllocationLineInput(Guid.CreateVersion7()));
    }

    private void RenewIds()
    {
        GroupId = Guid.CreateVersion7();
        RemainderId = Guid.CreateVersion7();
        RaiseId = Guid.CreateVersion7();
        plannedIds = new PlannedEntryIds();
    }

    private void ClearTargetsNotOffered()
    {
        ClearLinesNotOffered();
        RemainderKey = null;
    }

    private void ClearLinesNotOffered()
    {
        var offered = AllTargets.Select(target => target.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var line in lines.Where(line => line.TargetKey is not null && !offered.Contains(line.TargetKey)))
        {
            line.TargetKey = null;
        }
    }

    private (IReadOnlyDictionary<string, ErrorInfo> Errors, AllocationDraft? Draft) Build(AllocationMode mode)
    {
        var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);

        if (!IsOutside && Source is null)
        {
            errors[AllocationField.Source] = Error(TargetRequired);
        }

        var currency = Currency;
        var amount = EntryFormModel.Positive(AmountText, currency, AllocationField.Amount, errors, culture);

        if (OccurredOn > Today)
        {
            errors[AllocationField.Date] = Error(DateInFuture);
        }

        if (!string.IsNullOrEmpty(Note) && !EntryFormModel.IsValidNote(Note))
        {
            errors[AllocationField.Note] = Error(EntryFormModel.NoteInvalid);
        }

        var automatic = mode == AllocationMode.Automatic;
        if (lines.Count == 0 && !automatic)
        {
            errors[AllocationField.Lines] = Error(LinesRequired);
        }

        var all = AllTargets;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var drafts = new List<AllocationLineDraft>();
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            if (automatic && line.TargetKey is null && string.IsNullOrWhiteSpace(line.AmountText))
            {
                continue;
            }

            var target = line.TargetKey is null ? null : all.FirstOrDefault(offered => offered.Key == line.TargetKey);
            if (target is null)
            {
                errors[AllocationField.LineTarget(index)] = Error(TargetRequired);
            }
            else
            {
                // A lender and one of its loans conflict like the same target twice (the Api's allocation.duplicate_line).
                var conflicts = target.ConflictKeys.Overlaps(seen);
                if (!seen.Add(target.Key) || conflicts)
                {
                    errors[AllocationField.LineTarget(index)] = Error(DuplicateLine);
                }
            }

            var lineAmount = EntryFormModel.Positive(line.AmountText, currency, AllocationField.LineAmount(index), errors, culture);
            if (target is not null && lineAmount is not null)
            {
                drafts.Add(new AllocationLineDraft(line.Id, target, lineAmount, target.Kind == AllocationTargetKind.LoansOfBucket ? line.ShareIds : null));
            }
        }

        if (errors.Count > 0 || amount is null)
        {
            return (errors, null);
        }

        var note = string.IsNullOrEmpty(Note) ? null : Note;
        return (errors, new AllocationDraft(GroupId, amount, Source, OccurredOn, note, [.. tags], drafts)
        {
            Mode = mode,
            Targets = all,
            UnallocatedBucketId = unallocatedIds.TryGetValue(currency, out var unallocated) ? unallocated : null,
            PlannedIds = plannedIds,
        });
    }

    private static List<LoanDto> OpenOf(IReadOnlyList<LoanDto> loans) => [.. loans.Where(loan => loan.Status == LoanStatus.Open)];

    private static ErrorInfo Error(string code) => ErrorInfo.From(AppError.Validation(code));
}
