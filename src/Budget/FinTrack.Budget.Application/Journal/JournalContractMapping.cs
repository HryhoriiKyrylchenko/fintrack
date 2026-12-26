using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Application.Plans;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using AdjustmentDirection = FinTrack.Budget.Contracts.V1.Journal.AdjustmentDirection;
using Model = FinTrack.Budget.Domain.Journal;

namespace FinTrack.Budget.Application.Journal;

/// <summary>
/// Converts journal entries to the V1 contract, type by type. Written out explicitly, like
/// <c>BucketContractMapping</c>: a new entry type must be mapped deliberately (an unmapped one throws, a bug).
/// </summary>
internal static class JournalContractMapping
{
    /// <summary>
    /// The DTO of <paramref name="entry"/>; <paramref name="reversedBy"/> is the ID of the reversal that cancels it, if any;
    /// <paramref name="journal"/> holds, by ID, at least the entries that <paramref name="entry"/> refers to, directly or through another
    /// one (<see cref="ReferenceOf"/>; a repayment's lender is its borrow's).
    /// </summary>
    public static JournalEntryDto ToDto(JournalEntry entry, Guid? reversedBy, IReadOnlyDictionary<Guid, JournalEntry> journal) => entry switch
    {
        Borrow borrow => Common(borrow, JournalEntryType.Borrow, reversedBy) with
        {
            FromBucketId = borrow.LenderBucketId.Value,
            ToBucketId = borrow.ToBucketId?.Value,
            Amount = borrow.Principal,
            LoanId = borrow.LoanId.Value,
        },
        Repayment repayment => Common(repayment, JournalEntryType.Repayment, reversedBy) with
        {
            FromBucketId = repayment.FromBucketId?.Value,
            ToBucketId = LenderOf(repayment, journal).Value,
            Amount = repayment.Amount,
            LoanId = repayment.LoanId.Value,
        },
        PlanCreated created => Common(created, JournalEntryType.PlanCreated, reversedBy) with
        {
            BucketId = created.BucketId.Value,
            Amount = created.Amount,
            PlanId = created.PlanId.Value,
            FromMonth = created.ValidFrom,
            ToMonth = created.ValidTo,
        },
        PlanAmountChanged changed => Common(changed, JournalEntryType.PlanAmountChanged, reversedBy) with
        {
            BucketId = BucketOf(changed.PlanId, journal).Value,
            Amount = changed.Amount,
            PlanId = changed.PlanId.Value,
            FromMonth = changed.From,
        },
        PlanEndChanged ended => Common(ended, JournalEntryType.PlanEndChanged, reversedBy) with
        {
            BucketId = BucketOf(ended.PlanId, journal).Value,
            PlanId = ended.PlanId.Value,
            ToMonth = ended.ValidTo,
        },
        PlanPaused paused => Common(paused, JournalEntryType.PlanPaused, reversedBy) with
        {
            BucketId = BucketOf(paused.PlanId, journal).Value,
            PlanId = paused.PlanId.Value,
            PauseId = paused.PauseId.Value,
            FromMonth = paused.From,
            ToMonth = paused.To,
            PauseMode = PlanContractMapping.ToContract(paused.Mode),
        },
        PlanPauseChanged changed => Common(changed, JournalEntryType.PlanPauseChanged, reversedBy) with
        {
            BucketId = BucketOf(PlanOf(changed.PauseId, journal), journal).Value,
            PlanId = PlanOf(changed.PauseId, journal).Value,
            PauseId = changed.PauseId.Value,
            FromMonth = changed.From,
            ToMonth = changed.To,
            PauseMode = PlanContractMapping.ToContract(changed.Mode),
        },
        ShortfallWaived waived => Common(waived, JournalEntryType.ShortfallWaived, reversedBy) with
        {
            BucketId = BucketOf(waived.PlanId, journal).Value,
            PlanId = waived.PlanId.Value,
            Amount = waived.Amount,
        },
        LimitChanged changed => Common(changed, JournalEntryType.LimitChanged, reversedBy) with
        {
            BucketId = changed.BucketId.Value,
            Limit = changed.Limit,
        },
        RepaymentPlanChanged changed => Common(changed, JournalEntryType.RepaymentPlanChanged, reversedBy) with
        {
            BucketId = LenderOf(changed.LoanId, journal).Value,
            Amount = changed.Amount,
            LoanId = changed.LoanId.Value,
            FromMonth = changed.From,
        },
        OpeningBalance opening => Single(opening, JournalEntryType.OpeningBalance, reversedBy),
        Deposit deposit => Single(deposit, JournalEntryType.Deposit, reversedBy) with
        {
            PlanId = deposit.PlanId?.Value,
        },
        Spend spend => Single(spend, JournalEntryType.Spend, reversedBy),
        Adjustment adjustment => Single(adjustment, JournalEntryType.Adjustment, reversedBy) with
        {
            Direction = ToContract(adjustment.Direction),
        },
        Transfer transfer => Common(transfer, JournalEntryType.Transfer, reversedBy) with
        {
            FromBucketId = transfer.FromBucketId.Value,
            ToBucketId = transfer.ToBucketId.Value,
            FromAmount = transfer.FromAmount,
            ToAmount = transfer.ToAmount,
            Fee = transfer.Fee,
            Rate = transfer.Rate,
            PlanId = transfer.PlanId?.Value,
        },
        Reversal reversal => Common(reversal, JournalEntryType.Reversal, reversedBy) with
        {
            ReversedEntryId = reversal.ReversedEntryId.Value,
        },
        _ => throw new ArgumentOutOfRangeException(nameof(entry), entry?.GetType().Name, "Unknown journal entry type."),
    };

    /// <summary>
    /// The ID of the entry whose content <see cref="ToDto"/> needs besides <paramref name="entry"/>'s own, or <c>null</c>: a loan's borrow, a
    /// plan's creation, or a pause's (which refers to its plan in turn). A reversal needs only the ID it holds.
    /// </summary>
    public static Guid? ReferenceOf(JournalEntry entry) => entry switch
    {
        Repayment repayment => repayment.LoanId.Value,
        RepaymentPlanChanged changed => changed.LoanId.Value,
        PlanAmountChanged changed => changed.PlanId.Value,
        PlanEndChanged ended => ended.PlanId.Value,
        PlanPaused paused => paused.PlanId.Value,
        PlanPauseChanged changed => changed.PauseId.Value,
        ShortfallWaived waived => waived.PlanId.Value,
        OpeningBalance or Deposit or Spend or Adjustment or Transfer or Borrow or PlanCreated or LimitChanged or Reversal => null,
        _ => throw new ArgumentOutOfRangeException(nameof(entry), entry?.GetType().Name, "Unknown journal entry type."),
    };

    /// <summary>
    /// The Domain class of the contract's <paramref name="type"/>, or <c>null</c> for <see cref="JournalEntryType.BalanceObserved"/>, which
    /// Budget's journal does not hold (plan 2 C22).
    /// </summary>
    public static Type? DomainTypeOf(JournalEntryType type) => type switch
    {
        JournalEntryType.OpeningBalance => typeof(OpeningBalance),
        JournalEntryType.Deposit => typeof(Deposit),
        JournalEntryType.Spend => typeof(Spend),
        JournalEntryType.Transfer => typeof(Transfer),
        JournalEntryType.Reversal => typeof(Reversal),
        JournalEntryType.Adjustment => typeof(Adjustment),
        JournalEntryType.Borrow => typeof(Borrow),
        JournalEntryType.Repayment => typeof(Repayment),
        JournalEntryType.PlanCreated => typeof(PlanCreated),
        JournalEntryType.PlanAmountChanged => typeof(PlanAmountChanged),
        JournalEntryType.PlanEndChanged => typeof(PlanEndChanged),
        JournalEntryType.PlanPaused => typeof(PlanPaused),
        JournalEntryType.PlanPauseChanged => typeof(PlanPauseChanged),
        JournalEntryType.ShortfallWaived => typeof(ShortfallWaived),
        JournalEntryType.LimitChanged => typeof(LimitChanged),
        JournalEntryType.RepaymentPlanChanged => typeof(RepaymentPlanChanged),
        JournalEntryType.BalanceObserved => null,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown journal entry type."),
    };

    /// <summary>The lender of <paramref name="repayment"/>'s loan: its borrow's lender. A stored repayment always has its borrow.</summary>
    /// <exception cref="InvalidOperationException">The journal has no borrow with the loan's ID (a bug).</exception>
    public static BucketId LenderOf(Repayment repayment, IReadOnlyDictionary<Guid, JournalEntry> journal)
    {
        ArgumentNullException.ThrowIfNull(repayment);
        return LenderOf(repayment.LoanId, journal);
    }

    /// <summary>The lender of loan <paramref name="loanId"/>: its borrow's. A stored repayment or repayment-plan version always has its borrow.</summary>
    /// <exception cref="InvalidOperationException">The journal has no borrow with the loan's ID (a bug).</exception>
    public static BucketId LenderOf(LoanId loanId, IReadOnlyDictionary<Guid, JournalEntry> journal) =>
        journal.TryGetValue(loanId.Value, out var entry) && entry is Borrow borrow
            ? borrow.LenderBucketId
            : throw new InvalidOperationException($"An entry refers to loan {loanId}, which has no borrow.");

    /// <summary>The bucket of plan <paramref name="planId"/>: its <c>PlanCreated</c>'s. A stored plan change always has its plan.</summary>
    /// <exception cref="InvalidOperationException">The journal has no <c>PlanCreated</c> with the plan's ID (a bug).</exception>
    public static BucketId BucketOf(PlanId planId, IReadOnlyDictionary<Guid, JournalEntry> journal) =>
        journal.TryGetValue(planId.Value, out var entry) && entry is PlanCreated created
            ? created.BucketId
            : throw new InvalidOperationException($"An entry refers to plan {planId}, which has no PlanCreated.");

    /// <summary>The plan of pause <paramref name="pauseId"/>: its <c>PlanPaused</c>'s. A stored pause change always has its pause.</summary>
    /// <exception cref="InvalidOperationException">The journal has no <c>PlanPaused</c> with the pause's ID (a bug).</exception>
    public static PlanId PlanOf(PauseId pauseId, IReadOnlyDictionary<Guid, JournalEntry> journal) =>
        journal.TryGetValue(pauseId.Value, out var entry) && entry is PlanPaused paused
            ? paused.PlanId
            : throw new InvalidOperationException($"An entry refers to pause {pauseId}, which has no PlanPaused.");

    /// <summary>The contract's copy of <paramref name="direction"/>.</summary>
    public static AdjustmentDirection ToContract(Model.AdjustmentDirection direction) => direction switch
    {
        Model.AdjustmentDirection.Increase => AdjustmentDirection.Increase,
        Model.AdjustmentDirection.Decrease => AdjustmentDirection.Decrease,
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unknown adjustment direction."),
    };

    /// <summary>The domain's copy of <paramref name="direction"/>.</summary>
    public static Model.AdjustmentDirection ToDomain(AdjustmentDirection direction) => direction switch
    {
        AdjustmentDirection.Increase => Model.AdjustmentDirection.Increase,
        AdjustmentDirection.Decrease => Model.AdjustmentDirection.Decrease,
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unknown adjustment direction."),
    };

    private static JournalEntryDto Single(SingleBucketEntry entry, JournalEntryType type, Guid? reversedBy) =>
        Common(entry, type, reversedBy) with
        {
            BucketId = entry.BucketId.Value,
            Amount = entry.Amount,
        };

    private static JournalEntryDto Common(JournalEntry entry, JournalEntryType type, Guid? reversedBy) => new(
        entry.Id,
        type,
        entry.OccurredOn,
        entry.RecordedAt,
        entry.Note,
        [.. entry.Tags],
        entry.GroupId,
        entry.Source.Value,
        entry.ExternalId,
        BucketId: null,
        Amount: null,
        FromBucketId: null,
        ToBucketId: null,
        FromAmount: null,
        ToAmount: null,
        Fee: null,
        Rate: null,
        ReversedEntryId: null,
        ReversedBy: reversedBy);
}
