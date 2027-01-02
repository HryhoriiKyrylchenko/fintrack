using System.Globalization;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;

namespace FinTrack.Budget.Application.Journal;

/// <summary>
/// Writes Budget's journal entries, one or several together (plan 1b B15). The order, and what a repeat is, are those of
/// <see cref="JournalWritePath{TEntry, TState}"/>; this front adds what is Budget's own: "today" from the owner's settings
/// (<see cref="BudgetErrorCodes.SettingsNotFound"/> before the first save), any <c>Unallocated</c> bucket the draft created, saved in the
/// same commit (D5), and the replay checks.
/// </summary>
/// <remarks>
/// <para>
/// The replay checks, in this order: invariants 4 and 1 on one replay that includes every new entry
/// (<see cref="BudgetErrorCodes.LoanRepaymentExceedsOutstanding"/>, plan 1b B3; <see cref="BudgetErrorCodes.BucketInsufficientFunds"/>,
/// D2; each with the first day it breaks); the limit on the same replay (<see cref="BudgetErrorCodes.BucketLimitExceeded"/>, B12, with the
/// earliest date among the command's own entries that left their bucket above the limit of their date); for a definition entry or its
/// reversal, invariant 6 (<see cref="BudgetErrorCodes.PlanPastPeriodChanged"/> with the first month whose accrual would change, B8).
/// </para>
/// <para>
/// Only the entries being written are held to the limit, each at its own position in the replay that includes every new entry (a limit
/// raise written with a deposit too). So lowering a limit below what a bucket holds is allowed, and an exempt entry (an adjustment, a
/// reversal) is never refused because of earlier deposits.
/// </para>
/// <para>
/// Invariant 6 compares the state with the command's money entries added (the old journal plus every new entry that is not a
/// definition change) against the state with all of its entries: a backdated money entry may change an earlier month's limit cap (B8),
/// so a deposit written with a limit raise is judged only by its <c>LimitChanged</c>.
/// </para>
/// <para>
/// When invariant 6 refuses and the draft gives each entry its own parameters (<see cref="JournalDraft.EntryParameters"/>, plan 2 C12: a
/// bulk pause names a plan), the definition entries with the same parameters (a plan's lines) are replayed together (the old journal,
/// the command's money entries and that group's entries, against the same baseline), the groups in the order of their first entry.
/// The first group that changes a past month is reported with its own month and its parameters; when none does,
/// the combined month with the first entry's parameters. The extra replays run only on a refusal, and a command
/// that gives no parameters gets the month alone, as before. Such a command's entries' own refusals are listed once each, whichever
/// line they came from.
/// </para>
/// </remarks>
public sealed class JournalWriter(BudgetStateLoader loader, ILedger ledger, IOwnerContext owner, IClock clock)
{
    private readonly JournalWritePath<JournalEntry, BudgetSnapshot> path = new(
        ledger,
        BudgetLedger.Name,
        BudgetErrorCodes.EntryIdReused,
        loader.LoadAsync,
        (state, _) => Task.FromResult(TodayOf(state, clock)));

    /// <summary>Writes the one entry that <paramref name="draft"/> makes, after every check.</summary>
    /// <param name="entryId">The command's entry ID.</param>
    /// <param name="draft">Resolves the targets and builds the entry; fails for an unknown bucket.</param>
    /// <param name="cancellationToken">Cancels the read and the commit.</param>
    public ValueTask<Result> WriteAsync(Guid entryId, Func<JournalWriteContext, Result<JournalDraft>> draft, CancellationToken cancellationToken) =>
        WriteAsync([entryId], groupId: null, draft, cancellationToken);

    /// <summary>Writes the entries that <paramref name="draft"/> makes, in one commit, after every check.</summary>
    /// <param name="entryIds">The command's entry IDs, one per entry, distinct, in the order the draft builds the entries.</param>
    /// <param name="groupId">The command's group ID; required for several entries (the validators require it), <c>null</c> or a group for one.</param>
    /// <param name="draft">Resolves the targets and builds the entries, each with <see cref="JournalWriteContext.GroupId"/>; fails for an unknown bucket.</param>
    /// <param name="cancellationToken">Cancels the read and the commit.</param>
    /// <exception cref="ArgumentException">No entry ID, a repeated entry ID, or several entries without a group (bugs: the validators keep them out).</exception>
    /// <exception cref="InvalidOperationException">
    /// The draft's entries do not have the given IDs, in order, and group, or its entry parameters are not one list per entry (bugs).
    /// </exception>
    public async ValueTask<Result> WriteAsync(
        IReadOnlyList<Guid> entryIds,
        Guid? groupId,
        Func<JournalWriteContext, Result<JournalDraft>> draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return await path.WriteAsync(entryIds, groupId, input => Draft(input, draft), cancellationToken).ConfigureAwait(false);
    }

    // One reading of the clock, after loading: "today" and RecordedAt are the same instant.
    private static Result<JournalWriteMoment> TodayOf(BudgetSnapshot state, IClock clock)
    {
        if (state.Settings is not { } settings)
        {
            return Result.Fail<JournalWriteMoment>(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        var now = clock.UtcNow;
        return Result.Ok(new JournalWriteMoment(settings.Today(now), now));
    }

    private Result<JournalWriteDraft<JournalEntry>> Draft(JournalWriteInput<BudgetSnapshot> input, Func<JournalWriteContext, Result<JournalDraft>> draft)
    {
        var context = new JournalWriteContext(input.State, owner.OwnerId, input.EntryIds, input.GroupId, input.Today, input.Now);
        var drafted = draft(context);
        if (drafted.IsFailed)
        {
            return drafted.ToResult<JournalWriteDraft<JournalEntry>>();
        }

        var (entries, rules, entryParameters) = drafted.Value;
        if (entryParameters is not null && entryParameters.Count != entries.Count)
        {
            throw new InvalidOperationException("The draft's entry parameters must be one list per entry, in order.");
        }

        // A command that gives its entries parameters (a bulk pause) has lines that share their months and date, so the same refusal would
        // be listed once per line: the path lists each once.
        return Result.Ok(new JournalWriteDraft<JournalEntry>(
            entries,
            rules,
            written => CheckReplay(context, written, entryParameters),
            Saves: context.NewBuckets,
            ListRefusalsOnce: entryParameters is not null));
    }

    private static Result CheckReplay(
        JournalWriteContext context,
        IReadOnlyList<JournalEntry> written,
        IReadOnlyList<IReadOnlyList<(string Name, object Value)>?>? entryParameters)
    {
        var state = context.State;
        var replayed = BudgetState.Replay([.. state.Buckets, .. context.NewBuckets], [.. state.Journal, .. written], context.Today);
        if (replayed.FirstOverRepayment is { } overRepayment)
        {
            return Result.Fail(AppError.BusinessRule(
                BudgetErrorCodes.LoanRepaymentExceedsOutstanding,
                ("date", overRepayment.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        }

        if (replayed.FirstOverdraft is { } overdraft)
        {
            return Result.Fail(AppError.BusinessRule(
                BudgetErrorCodes.BucketInsufficientFunds,
                ("date", overdraft.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        }

        // The limit (B12): only the command's own entries are checked, each against the limit of its date.
        var writtenIds = written.Select(entry => entry.Id).ToHashSet();
        if (replayed.LimitBreaches.Where(breach => writtenIds.Contains(breach.EntryId.Value)).Select(breach => (DateOnly?)breach.Date).Min() is { } exceeded)
        {
            return Result.Fail(AppError.BusinessRule(
                BudgetErrorCodes.BucketLimitExceeded,
                ("date", exceeded.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
        }

        // Invariant 6 (B8): a definition entry, or the reversal of one, never changes a month before the current one. The command's
        // money entries are part of the baseline: they may change a past cap.
        var definitions = written.Where(entry => IsDefinitionChange(entry, state)).ToList();
        if (definitions.Count > 0)
        {
            var money = written.Except(definitions).ToList();
            var baseline = money.Count == 0
                ? context.Balances
                : BudgetState.Replay([.. state.Buckets, .. context.NewBuckets], [.. state.Journal, .. money], context.Today);
            if (baseline.FirstPastPeriodChange(replayed) is { } month)
            {
                return Result.Fail(entryParameters is null
                    ? AppError.BusinessRule(BudgetErrorCodes.PlanPastPeriodChanged, ("month", month.ToString()))
                    : NamedPastPeriodChange(state, context, written, money, baseline, month, entryParameters));
            }
        }

        return Result.Ok();
    }

    // Invariant 6 refused a command whose draft gives its entries parameters (a bulk command naming the plan). The definition entries
    // with the same parameters (a plan's lines) are replayed together, the groups in the order of their first entry, each with the
    // command's money entries and against the same baseline. The first group that changes a past month is named, with its own month
    // and its parameters; when none does, the combined month is named with the first entry's parameters.
    private static AppError NamedPastPeriodChange(
        BudgetSnapshot state,
        JournalWriteContext context,
        IReadOnlyList<JournalEntry> written,
        IReadOnlyList<JournalEntry> money,
        BudgetState baseline,
        YearMonth combined,
        IReadOnlyList<IReadOnlyList<(string Name, object Value)>?> entryParameters)
    {
        var groups = Enumerable.Range(0, written.Count)
            .Where(index => !money.Contains(written[index]))
            .GroupBy(index => entryParameters[index] is { } named
                ? string.Join(';', named.Select(pair => $"{pair.Name}={pair.Value}"))
                : $"#{index}")
            .ToList();
        foreach (var group in groups)
        {
            var together = BudgetState.Replay(
                [.. state.Buckets, .. context.NewBuckets], [.. state.Journal, .. money, .. group.Select(index => written[index])], context.Today);
            if (baseline.FirstPastPeriodChange(together) is { } own)
            {
                return PastPeriodChanged(own, entryParameters[group.First()]);
            }
        }

        return PastPeriodChanged(combined, entryParameters[0]);
    }

    private static AppError PastPeriodChanged(YearMonth month, IReadOnlyList<(string Name, object Value)>? parameters) =>
        AppError.BusinessRule(BudgetErrorCodes.PlanPastPeriodChanged, [("month", month.ToString()), .. parameters ?? []]);

    // A definition entry (a plan, a pause, a waiver, a limit, a repayment plan), or a reversal of one. Money entries are not held to
    // invariant 6: a backdated deposit corrects what a bucket held (B8).
    private static bool IsDefinitionChange(JournalEntry entry, BudgetSnapshot state) =>
        entry is IDefinitionEntry
        || (entry is Reversal reversal && state.FindEntry(reversal.ReversedEntryId.Value) is IDefinitionEntry);
}

/// <summary>What a command's draft gets: the state, the owner, the entries' IDs and group, today, now, and target resolution.</summary>
public sealed class JournalWriteContext
{
    private readonly List<Bucket> newBuckets = [];

    internal JournalWriteContext(BudgetSnapshot state, OwnerId owner, IReadOnlyList<JournalEntryId> entryIds, Guid? groupId, DateOnly today, DateTimeOffset now)
    {
        State = state;
        Owner = owner;
        EntryIds = entryIds;
        GroupId = groupId;
        Today = today;
        Now = now;
    }

    /// <summary>The state the command is checked against.</summary>
    public BudgetSnapshot State { get; }

    /// <summary>The balances of <see cref="State"/> as of <see cref="Today"/>.</summary>
    public BudgetState Balances => State.StateAsOf(Today);

    /// <summary>The owner.</summary>
    public OwnerId Owner { get; }

    /// <summary>The new entries' IDs, in the order the draft builds the entries.</summary>
    public IReadOnlyList<JournalEntryId> EntryIds { get; }

    /// <summary>The new entry's ID, for a command that writes one entry.</summary>
    /// <exception cref="InvalidOperationException">The command writes several entries (use <see cref="EntryIds"/>).</exception>
    public JournalEntryId EntryId => EntryIds.Count == 1
        ? EntryIds[0]
        : throw new InvalidOperationException("This command writes several entries; use EntryIds.");

    /// <summary>The command's group, set on each of its entries; <c>null</c> for an entry written alone.</summary>
    public Guid? GroupId { get; }

    /// <summary>Today in the owner's time zone.</summary>
    public DateOnly Today { get; }

    /// <summary>Now, from the clock: the entries' <c>RecordedAt</c>.</summary>
    public DateTimeOffset Now { get; }

    /// <summary><c>Unallocated</c> buckets created by <see cref="ResolveTarget"/>; written in the same commit as the entries.</summary>
    public IReadOnlyList<Bucket> NewBuckets => newBuckets;

    /// <summary>
    /// The bucket a command names: by ID (<see cref="BudgetErrorCodes.BucketNotFound"/> when the owner has
    /// none), or the <c>Unallocated</c> bucket of a currency, created when it does not exist yet (one per
    /// currency, also when several targets of one command name it).
    /// </summary>
    public Result<Bucket> ResolveTarget(Guid? bucketId, Currency? unallocated)
    {
        if (bucketId is { } id)
        {
            return State.FindBucket(id) is { } bucket
                ? Result.Ok(bucket)
                : Result.Fail<Bucket>(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        var currency = unallocated ?? throw new InvalidOperationException("A target needs a bucket ID or a currency; the validators require one.");
        if ((State.FindUnallocated(currency) ?? newBuckets.Find(bucket => bucket.Currency == currency)) is { } existing)
        {
            return Result.Ok(existing);
        }

        var created = Bucket.Unallocated(BucketId.From(Guid.CreateVersion7(Now)), Owner, currency);
        newBuckets.Add(created);
        return Result.Ok(created);
    }

    /// <summary>The rules every target bucket has: active (<see cref="BudgetErrorCodes.BucketArchived"/>) and in the amount's currency (<see cref="BudgetErrorCodes.BucketCurrencyMismatch"/>).</summary>
    public static Result CheckBucket(Bucket bucket, Money amount)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        ArgumentNullException.ThrowIfNull(amount);

        if (bucket.Status == BucketStatus.Archived)
        {
            return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.BucketArchived));
        }

        return bucket.Currency != amount.Currency
            ? Result.Fail(AppError.BusinessRule(BudgetErrorCodes.BucketCurrencyMismatch))
            : Result.Ok();
    }
}

/// <summary>A command's draft: the entries it would write (or why each cannot be built) and its rules about the buckets.</summary>
/// <param name="Entries">One per entry ID of the command, in order: the built entry, or the entry's own rule failures.</param>
/// <param name="Rules">The bucket rules (archived, currency, the type's own rule).</param>
/// <param name="EntryParameters">
/// <c>null</c> for most commands. A command that writes definition entries for several plans gives, one list per entry in order (a list
/// may be <c>null</c>), the error parameters that name the entry (for example <c>planId</c>). When invariant 6 refuses such a command,
/// <see cref="JournalWriter"/> replays the entries with the same parameters together (a plan's lines), the groups in the order of their
/// first entry, and reports the first group that changes a past month with its month and its parameters; when none does, the combined
/// month with the first entry's parameters. Without them the answer is
/// the month only. With them, the entries' own refusals are listed once each (lines of a bulk command share their months and date).
/// </param>
public sealed record JournalDraft(
    IReadOnlyList<Result<JournalEntry>> Entries,
    Result Rules,
    IReadOnlyList<IReadOnlyList<(string Name, object Value)>?>? EntryParameters = null)
{
    /// <summary>The draft of a command that writes one entry.</summary>
    /// <param name="entry">The built entry, or its own rule failures.</param>
    /// <param name="rules">The bucket rules.</param>
    public JournalDraft(Result<JournalEntry> entry, Result rules)
        : this([entry], rules)
    {
    }
}
