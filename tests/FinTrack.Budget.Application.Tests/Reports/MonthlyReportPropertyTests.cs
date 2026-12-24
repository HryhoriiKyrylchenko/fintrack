using CsCheck;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using AdjustmentDirection = FinTrack.Budget.Contracts.V1.Journal.AdjustmentDirection;

namespace FinTrack.Budget.Application.Tests.Reports;

/// <summary>
/// The properties of plan 2 step 8, on random histories in two currencies run through the real handlers (buckets, an investment bucket,
/// opening balances, deposits, spends, adjustments both ways, same- and cross-currency transfers with fees, borrows into a bucket and to the
/// outside, repayments from a bucket and from the outside, reversals), for a random month: (1) the income of a section equals an independent sum
/// of the effective deposits dated in the month, filtered from the journal; (2) the identity of every currency, with the start and the end
/// computed independently from <see cref="BudgetSnapshot.StateOn"/>, not from the report. Today is 8 December 2026 in Warsaw.
/// </summary>
public class MonthlyReportPropertyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly YearMonth Current = new(2026, 12);

    internal enum Kind
    {
        OpeningBalance,
        Deposit,
        Spend,
        AdjustUp,
        AdjustDown,
        Transfer,
        BorrowIntoBucket,
        BorrowOutside,
        Repay,
        Reverse,
    }

    internal sealed record Operation(Kind Kind, int A, int B, long Units, long OtherUnits, int DaysBack, bool Fee, bool Unallocated, Guid IdSeed);

    // Money in, transfers and loans are drawn more often than the rest, so that most months have several kinds of line.
    private static readonly Gen<Kind> Kinds = Gen.Frequency(
        (10, Gen.Enum<Kind>()),
        (4, Gen.OneOf(Gen.Const(Kind.OpeningBalance), Gen.Const(Kind.Deposit))),
        (4, Gen.Const(Kind.Transfer)),
        (3, Gen.OneOf(Gen.Const(Kind.BorrowIntoBucket), Gen.Const(Kind.BorrowOutside), Gen.Const(Kind.Repay))));

    private static readonly Gen<Operation> Operations =
        Gen.Select(
            Gen.Select(Kinds, Gen.Int[0, 50], Gen.Int[0, 50], Gen.Long[1, 30_000], Gen.Long[1, 30_000], (kind, a, b, units, other) => (kind, a, b, units, other)),
            Gen.Select(Gen.Int[0, 120], Gen.Bool, Gen.Bool, Gen.Guid, (daysBack, fee, unallocated, id) => (daysBack, fee, unallocated, id)),
            (first, second) => new Operation(first.kind, first.a, first.b, first.units, first.other, second.daysBack, second.fee, second.unallocated, second.id));

    internal static readonly Gen<(Operation[] Operations, int MonthsBack)> Histories = Gen.Select(Operations.Array[1, 40], Gen.Int[0, 4], (operations, back) => (operations, back));

    [Fact]
    public void Income_EqualsTheIndependentSumOfEffectiveDeposits() =>
        Histories.Sample(history =>
        {
            var run = new Run();
            run.Play(history.Operations);
            run.CheckIncome(Current.AddMonths(-history.MonthsBack));
        });

    [Fact]
    public void TheChangeOfEveryCurrency_IsExplainedByTheLines_AndMatchesTheIndependentNetWorth() =>
        Histories.Sample(history =>
        {
            var run = new Run();
            run.Play(history.Operations);
            run.CheckIdentity(Current.AddMonths(-history.MonthsBack));
        });

    [Fact]
    public void Histories_ReachEveryKindOfLine()
    {
        var seen = new HashSet<string>();

        Histories.Sample(
            history =>
            {
                var run = new Run();
                run.Play(history.Operations);
                var kinds = run.CheckIdentity(Current.AddMonths(-history.MonthsBack));

                // CsCheck runs samples on several threads.
                lock (seen)
                {
                    seen.UnionWith(kinds);
                }
            },
            iter: 400);

        seen.ShouldBe(
            [
                "Income", "OpeningBalances", "Spends", "TransfersIn", "TransfersOut", "AdjustmentsUp", "AdjustmentsDown", "LoansIntoBucket",
                "LoansToOutside", "RepaidFromBucket", "RepaidFromOutside", "CrossCurrencyTransferWithFee", "Reversal",
            ],
            ignoreOrder: true);
    }

    /// <summary>One owner's history, run through the real handlers against <c>InMemoryBudget</c>.</summary>
    internal sealed class Run
    {
        private readonly ReportBudget budget = new ReportBudget(Now).WithSettings(Currency.Pln);

        /// <summary>The budget the history is played into.</summary>
        public ReportBudget Budget => budget;

        public Run()
        {
            budget.Bucket("Main", Currency.Pln);
            budget.Bucket("Trip", Currency.Pln);
            budget.Bucket("Euro", Currency.Eur);
            budget.Bucket("Coins", Currency.Eur, BucketKind.Investment, InvestmentProfile.Crypto);
        }

        public void Play(IEnumerable<Operation> operations)
        {
            foreach (var operation in operations)
            {
                // Refused commands are part of the history's noise: only what was accepted is in the journal.
                if (Interpret(operation) is { } command)
                {
                    budget.Send(command);
                }
            }
        }

        public void CheckIncome(YearMonth month)
        {
            var report = Report(month);
            var reversed = ReversedIds();

            foreach (var currency in new[] { Currency.Pln, Currency.Eur })
            {
                var expected = budget.Budget.Journal
                    .OfType<Deposit>()
                    .Where(deposit => !reversed.Contains(deposit.Id) && deposit.OccurredOn >= month.FirstDay && deposit.OccurredOn <= report.EndDay && deposit.Amount.Currency == currency)
                    .Sum(deposit => deposit.Amount.Amount);

                (report.Currencies.SingleOrDefault(section => section.Currency == currency)?.Income.Amount ?? 0m).ShouldBe(expected, $"income in {currency.Code} of {month}");
            }
        }

        // Checks the identity per currency and answers which kinds of line the month had (for the coverage test).
        public HashSet<string> CheckIdentity(YearMonth month)
        {
            var report = Report(month);
            var snapshot = new BudgetStateLoader(budget.Budget, budget.Budget).LoadAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult().Value;
            var startState = snapshot.StateOn(month.FirstDay.AddDays(-1));
            var endState = snapshot.StateOn(report.EndDay);
            var seen = new HashSet<string>();

            foreach (var currency in new[] { Currency.Pln, Currency.Eur })
            {
                var start = NetWorth(snapshot, startState, currency);
                var end = NetWorth(snapshot, endState, currency);
                var section = report.Currencies.SingleOrDefault(candidate => candidate.Currency == currency);

                if (section is null)
                {
                    // No section means nothing to show: no net worth at either point and no line.
                    start.ShouldBe(0m, $"start in {currency.Code} of {month}");
                    end.ShouldBe(0m, $"end in {currency.Code} of {month}");
                    continue;
                }

                section.NetWorthStart.Amount.ShouldBe(start, $"start in {currency.Code} of {month}");
                section.NetWorthEnd.Amount.ShouldBe(end, $"end in {currency.Code} of {month}");

                var explained = section.Income.Amount + section.OpeningBalances.Amount + section.TransfersIn.Amount - section.TransfersOut.Amount
                    - section.Spends.Amount + section.AdjustmentsUp.Amount - section.AdjustmentsDown.Amount
                    - section.LoansOpenedToOutside.Amount + section.LoansRepaidFromOutside.Amount;
                (end - start).ShouldBe(explained, $"change in {currency.Code} of {month}");

                Note(seen, "Income", section.Income);
                Note(seen, "OpeningBalances", section.OpeningBalances);
                Note(seen, "Spends", section.Spends);
                Note(seen, "TransfersIn", section.TransfersIn);
                Note(seen, "TransfersOut", section.TransfersOut);
                Note(seen, "AdjustmentsUp", section.AdjustmentsUp);
                Note(seen, "AdjustmentsDown", section.AdjustmentsDown);
                Note(seen, "LoansToOutside", section.LoansOpenedToOutside);
                Note(seen, "RepaidFromOutside", section.LoansRepaidFromOutside);
                if (section.LoansOpened.Amount > section.LoansOpenedToOutside.Amount)
                {
                    seen.Add("LoansIntoBucket");
                }

                if (section.LoansRepaid.Amount > section.LoansRepaidFromOutside.Amount)
                {
                    seen.Add("RepaidFromBucket");
                }
            }

            if (budget.Budget.Journal.OfType<Transfer>().Any(transfer => transfer.Fee is not null && transfer.FromAmount.Currency != transfer.ToAmount.Currency))
            {
                seen.Add("CrossCurrencyTransferWithFee");
            }

            if (budget.Budget.Journal.OfType<Reversal>().Any())
            {
                seen.Add("Reversal");
            }

            return seen;
        }

        private static void Note(HashSet<string> seen, string name, Money line)
        {
            if (line.Amount != 0m)
            {
                seen.Add(name);
            }
        }

        // The sum of Available over every bucket of the currency in the state, summed here and not read from the report.
        private static decimal NetWorth(BudgetSnapshot snapshot, BudgetState state, Currency currency) =>
            snapshot.Buckets.Where(bucket => bucket.Currency == currency).Sum(bucket => state.BalanceOf(bucket.BucketId).Available.Amount);

        private IReadOnlySet<Guid> ReversedIds() => budget.Budget.Journal.OfType<Reversal>().Select(reversal => reversal.ReversedEntryId.Value).ToHashSet();

        private MonthlyReportDto Report(YearMonth month)
        {
            var result = budget.ReportAsync(month).GetAwaiter().GetResult();
            result.IsSuccess.ShouldBeTrue(string.Join(", ", result.Errors.Select(error => error.Message)));
            return result.Value;
        }

        private object? Interpret(Operation operation)
        {
            var id = Version7(operation.IdSeed);
            var occurredOn = Today.AddDays(-operation.DaysBack);
            var active = budget.Budget.Buckets.Where(bucket => bucket.Status == Domain.Buckets.BucketStatus.Active).ToList();
            var amountUnits = operation.Units / 100m;

            switch (operation.Kind)
            {
                case Kind.OpeningBalance or Kind.Deposit or Kind.Spend or Kind.AdjustUp or Kind.AdjustDown:
                    var target = Target(operation.Unallocated, operation.A, active);
                    var amount = Money.From(operation.Kind == Kind.Spend ? Cents(operation.Units / 10) : amountUnits, target.Currency);
                    return operation.Kind switch
                    {
                        Kind.OpeningBalance => new AddOpeningBalance(id, amount, occurredOn, target.BucketId, target.Unallocated, null, []),
                        Kind.Deposit => new AddDeposit(id, amount, occurredOn, target.BucketId, target.Unallocated, null, []),
                        Kind.Spend => new AddSpend(id, amount, occurredOn, target.BucketId, target.Unallocated, null, []),
                        _ => new AddAdjustment(id, amount, operation.Kind == Kind.AdjustUp ? AdjustmentDirection.Increase : AdjustmentDirection.Decrease,
                            occurredOn, target.BucketId, target.Unallocated, "Recount", []),
                    };

                case Kind.Transfer:
                    if (active.Count < 2)
                    {
                        return null;
                    }

                    var from = active[operation.A % active.Count];
                    var others = active.Where(bucket => bucket.Id != from.Id).ToList();
                    var to = others[operation.B % others.Count];
                    var sent = Money.From(Cents(operation.Units / 5), from.Currency);
                    var feeAmount = decimal.Round(sent.Amount / 10m, 2, MidpointRounding.ToZero);
                    var fee = operation.Fee && feeAmount >= 0.01m && feeAmount < sent.Amount ? Money.From(feeAmount, from.Currency) : null;
                    var received = from.Currency == to.Currency
                        ? sent - (fee ?? Money.Zero(from.Currency))
                        : Money.From(Cents(operation.OtherUnits / 5), to.Currency);
                    return new AddTransfer(id, sent, received, fee, occurredOn, from.Id, null, to.Id, null, null, []);

                case Kind.BorrowIntoBucket or Kind.BorrowOutside:
                    var lenders = active.Where(bucket => bucket.Kind == Domain.Buckets.BucketKind.Savings && bucket.SystemRole == Domain.Buckets.BucketSystemRole.None).ToList();
                    if (lenders.Count == 0)
                    {
                        return null;
                    }

                    var lender = lenders[operation.A % lenders.Count];
                    var principal = Money.From(Cents(operation.Units / 5), lender.Currency);
                    var destinations = active.Where(bucket => bucket.Currency == lender.Currency && bucket.Id != lender.Id).ToList();
                    return operation.Kind == Kind.BorrowIntoBucket && destinations.Count > 0
                        ? new AddBorrow(id, lender.Id, principal, occurredOn, destinations[operation.B % destinations.Count].Id, null, null, [])
                        : new AddBorrow(id, lender.Id, principal, occurredOn, null, null, null, []);

                case Kind.Repay:
                    var open = BudgetState.Replay(budget.Budget.Buckets, budget.Budget.Journal, Today).Loans.Where(loan => loan.Status == LoanStatus.Open).ToList();
                    if (open.Count == 0)
                    {
                        return null;
                    }

                    var loan = open[operation.A % open.Count];
                    var borrow = budget.Budget.Journal.OfType<Borrow>().Single(candidate => candidate.LoanId == loan.LoanId);
                    var paid = Math.Min(Cents(operation.Units / 10), loan.Outstanding.Amount);
                    var payers = active.Where(bucket => bucket.Currency == loan.Outstanding.Currency && bucket.Id != borrow.LenderBucketId.Value).ToList();
                    return new AddRepayment(
                        id,
                        borrow.Id,
                        Money.From(paid, loan.Outstanding.Currency),
                        occurredOn < borrow.OccurredOn ? borrow.OccurredOn : occurredOn,
                        operation.Unallocated || payers.Count == 0 ? null : payers[operation.B % payers.Count].Id,
                        null,
                        null,
                        []);

                default:
                    var reversible = budget.Budget.Journal.Where(entry => entry is not Reversal).ToList();
                    return reversible.Count == 0 ? null : new ReverseEntry(id, reversible[operation.A % reversible.Count].Id, Today, null, []);
            }
        }

        // Whole cents, at least one.
        private static decimal Cents(long units) => Math.Max(1L, units) / 100m;

        private static (Guid? BucketId, Currency? Unallocated, Currency Currency) Target(bool unallocated, int index, List<Domain.Buckets.Bucket> active)
        {
            if (unallocated || active.Count == 0)
            {
                var chosen = index % 2 == 0 ? Currency.Pln : Currency.Eur;
                return (null, chosen, chosen);
            }

            var bucket = active[index % active.Count];
            return (bucket.Id, null, bucket.Currency);
        }

        // A version 7 UUID derived from a generated GUID, so a failing case can be replayed from its seed.
        private static Guid Version7(Guid seed)
        {
            var bytes = seed.ToByteArray(bigEndian: true);
            bytes[6] = (byte)((bytes[6] & 0x0F) | 0x70);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes, bigEndian: true);
        }
    }
}
