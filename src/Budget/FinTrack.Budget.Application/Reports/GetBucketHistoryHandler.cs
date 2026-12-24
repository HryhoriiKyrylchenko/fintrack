using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Application.Reports;

/// <summary>
/// Answers <see cref="GetBucketHistory"/> (plan 2 step 23, C6): balances from one replay of every month end
/// (<see cref="BudgetState.ReplayMonthEnds"/>), movements from the effective entries of each month through the point's day. Read only.
/// </summary>
public sealed class GetBucketHistoryHandler(BudgetStateLoader loader, IClock clock)
    : IQueryHandler<GetBucketHistory, Result<BucketHistoryDto>>
{
    /// <inheritdoc />
    public async ValueTask<Result<BucketHistoryDto>> Handle(GetBucketHistory query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<BucketHistoryDto>();
        }

        var snapshot = loaded.Value;
        if (snapshot.Settings is not { } settings)
        {
            return Result.Fail<BucketHistoryDto>(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        var today = settings.Today(clock.UtcNow);
        var range = ReportRange.Resolve(query.From, query.To, YearMonth.FromDate(today));
        if (range.IsFailed)
        {
            return range.ToResult<BucketHistoryDto>();
        }

        if (snapshot.FindBucket(query.BucketId) is not { } bucket)
        {
            return Result.Fail<BucketHistoryDto>(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        var effective = snapshot.Effective().ToList();
        var lenders = effective.OfType<Borrow>().ToDictionary(borrow => borrow.LoanId, borrow => borrow.LenderBucketId);
        var byMonth = effective.ToLookup(entry => YearMonth.FromDate(entry.OccurredOn));
        var monthEnds = BudgetState.ReplayMonthEnds(snapshot.Buckets, snapshot.Journal, today, range.Value.From, range.Value.To);

        IReadOnlyList<BucketHistoryPointDto> points =
        [
            .. monthEnds.Select(end => Point(
                end,
                bucket.BucketId,
                MovementsOf(bucket, byMonth[end.Month].Where(entry => entry.OccurredOn <= end.Day), lenders))),
        ];

        return Result.Ok(new BucketHistoryDto(bucket.Id, bucket.Currency, today, range.Value.From, range.Value.To, points));
    }

    private static BucketHistoryPointDto Point(MonthEnd end, BucketId bucketId, Movements moved)
    {
        var balance = end.State.BalanceOf(bucketId);
        return new BucketHistoryPointDto(
            end.Month,
            end.Day,
            balance.Available,
            balance.NetContributed,
            balance.OutstandingPrincipal,
            moved.OpeningBalance,
            moved.Deposits,
            moved.Spends,
            moved.TransfersIn,
            moved.TransfersOut,
            moved.AdjustmentsUp,
            moved.AdjustmentsDown,
            moved.LentOut,
            moved.RepaidToBucket,
            moved.BorrowedIn,
            moved.RepaidFromBucket);
    }

    // What the entries moved in this bucket. A bucket can be a lender and a borrower, so loans and repayments have two figures each.
    private static Movements MovementsOf(Bucket bucket, IEnumerable<JournalEntry> entries, Dictionary<LoanId, BucketId> lenders)
    {
        var id = bucket.BucketId;
        var moved = new Movements(bucket.Currency);
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case OpeningBalance opening when opening.BucketId == id:
                    moved.OpeningBalance += opening.Amount;
                    break;
                case Deposit deposit when deposit.BucketId == id:
                    moved.Deposits += deposit.Amount;
                    break;
                case Spend spend when spend.BucketId == id:
                    moved.Spends += spend.Amount;
                    break;
                case Adjustment { Direction: AdjustmentDirection.Increase } increase when increase.BucketId == id:
                    moved.AdjustmentsUp += increase.Amount;
                    break;
                case Adjustment { Direction: AdjustmentDirection.Decrease } decrease when decrease.BucketId == id:
                    moved.AdjustmentsDown += decrease.Amount;
                    break;
                case Transfer transfer:
                    if (transfer.ToBucketId == id)
                    {
                        moved.TransfersIn += transfer.ToAmount;
                    }

                    if (transfer.FromBucketId == id)
                    {
                        moved.TransfersOut += transfer.FromAmount;
                    }

                    break;
                case Borrow borrow:
                    if (borrow.LenderBucketId == id)
                    {
                        moved.LentOut += borrow.Principal;
                    }

                    if (borrow.ToBucketId == id)
                    {
                        moved.BorrowedIn += borrow.Principal;
                    }

                    break;
                case Repayment repayment:
                    if (lenders.TryGetValue(repayment.LoanId, out var lender) && lender == id)
                    {
                        moved.RepaidToBucket += repayment.Amount;
                    }

                    if (repayment.FromBucketId == id)
                    {
                        moved.RepaidFromBucket += repayment.Amount;
                    }

                    break;
            }
        }

        return moved;
    }

    // One month's movements, all zero to begin with.
    private sealed class Movements(Currency currency)
    {
        public Money OpeningBalance { get; set; } = Money.Zero(currency);

        public Money Deposits { get; set; } = Money.Zero(currency);

        public Money Spends { get; set; } = Money.Zero(currency);

        public Money TransfersIn { get; set; } = Money.Zero(currency);

        public Money TransfersOut { get; set; } = Money.Zero(currency);

        public Money AdjustmentsUp { get; set; } = Money.Zero(currency);

        public Money AdjustmentsDown { get; set; } = Money.Zero(currency);

        public Money LentOut { get; set; } = Money.Zero(currency);

        public Money RepaidToBucket { get; set; } = Money.Zero(currency);

        public Money BorrowedIn { get; set; } = Money.Zero(currency);

        public Money RepaidFromBucket { get; set; } = Money.Zero(currency);
    }
}
