using CsCheck;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Domain.Tests.Repayments;

/// <summary>
/// Property-based tests of <see cref="ProportionalRepayment"/> (plan 2 C13, step 12): for any open loans and any payment up to their
/// total, the shares sum exactly to the payment, none is above its loan's outstanding, the result is (for distinct
/// outstanding principals) independent of the input order, a larger outstanding never gets a smaller share, and each share is less than
/// one minor unit below and at most one above its exact proportional share. Amounts are in PLN and in JPY, which has
/// no decimal places, so its minor unit is one yen.
/// </summary>
public class ProportionalRepaymentPropertyTests
{
    // Amounts in minor units: groszy or whole yen.
    private sealed record Case(long[] OutstandingUnits, long PaymentUnits, Currency Currency)
    {
        public decimal Unit => Currency == Currency.Jpy ? 1m : 0.01m;

        public Money Money(long units) => FinTrack.Shared.Kernel.Monetary.Money.From(units * Unit, Currency);
    }

    // Outstanding principals of 1 to 50,000 minor units (small values make ties and tiny loans frequent), then a payment from zero to
    // the total, with the edges (zero, the total) generated often.
    private static readonly Gen<long> LoanUnits = Gen.OneOf(Gen.Long[1, 50_000], Gen.Long[1, 5]);

    private static readonly Gen<Case> Cases =
        LoanUnits.Array[1, 7].SelectMany(outstanding =>
        {
            var total = outstanding.Sum();
            return Gen.Select(
                Gen.OneOf(Gen.Long[0, total], Gen.Const(0L), Gen.Const(total), Gen.Const(Math.Max(0L, total - 1))),
                Gen.OneOf(Gen.Const(Currency.Pln), Gen.Const(Currency.Jpy)),
                (payment, currency) => new Case(outstanding, payment, currency));
        });

    [Fact]
    public void TheShares_SumExactlyToThePayment_AndNoneIsAboveItsLoan() =>
        Cases.Sample(@case =>
        {
            var loans = Loans(@case);
            var shares = ProportionalRepayment.Distribute(@case.Money(@case.PaymentUnits), loans);
            var outstanding = loans.ToDictionary(loan => loan.LoanId, loan => loan.Outstanding);
            return shares.Sum(share => share.Amount.Amount) == @case.Money(@case.PaymentUnits).Amount
                && shares.Count == loans.Count
                && shares.All(share => share.Amount.Amount >= 0m && share.Amount <= outstanding[share.LoanId])
                && shares.Select(share => share.LoanId).Distinct().Count() == loans.Count;
        });

    [Fact]
    public void ForDistinctOutstandingPrincipals_TheInputOrderChangesNothing() =>
        Cases.Where(@case => @case.OutstandingUnits.Distinct().Count() == @case.OutstandingUnits.Length).Sample(@case =>
        {
            var loans = Loans(@case);
            var shares = ProportionalRepayment.Distribute(@case.Money(@case.PaymentUnits), loans);
            var reversed = ProportionalRepayment.Distribute(@case.Money(@case.PaymentUnits), [.. Enumerable.Reverse(loans)]);
            return shares.SequenceEqual(reversed);
        });

    [Fact]
    public void TheSharesAreListedLargestOutstandingFirst_AndALargerOutstandingNeverGetsASmallerShare() =>
        Cases.Sample(@case =>
        {
            var loans = Loans(@case);
            var shares = ProportionalRepayment.Distribute(@case.Money(@case.PaymentUnits), loans);
            var outstanding = loans.ToDictionary(loan => loan.LoanId, loan => loan.Outstanding);
            for (var left = 0; left < shares.Count; left++)
            {
                for (var right = left + 1; right < shares.Count; right++)
                {
                    var larger = outstanding[shares[left].LoanId];
                    var smaller = outstanding[shares[right].LoanId];
                    if (larger < smaller || (larger > smaller && shares[left].Amount < shares[right].Amount))
                    {
                        return false;
                    }
                }
            }

            return true;
        });

    [Fact]
    public void AtEqualOutstanding_AnEarlierLoanNeverGetsLessThanALaterOne() =>
        Cases.Sample(@case =>
        {
            var loans = Loans(@case);
            var shares = ProportionalRepayment.Distribute(@case.Money(@case.PaymentUnits), loans);
            var position = loans.Select((loan, index) => (loan.LoanId, index)).ToDictionary(pair => pair.LoanId, pair => pair.index);
            var outstanding = loans.ToDictionary(loan => loan.LoanId, loan => loan.Outstanding);
            return shares.All(early => shares.All(late =>
                outstanding[early.LoanId] != outstanding[late.LoanId]
                || position[early.LoanId] >= position[late.LoanId]
                || early.Amount >= late.Amount));
        });

    [Fact]
    public void EachShare_IsWithinOneMinorUnitOfItsExactProportionalShare() =>
        Cases.Sample(@case =>
        {
            var loans = Loans(@case);
            var shares = ProportionalRepayment.Distribute(@case.Money(@case.PaymentUnits), loans);
            var total = loans.Sum(loan => loan.Outstanding.Amount);
            var payment = @case.Money(@case.PaymentUnits).Amount;
            var outstanding = loans.ToDictionary(loan => loan.LoanId, loan => loan.Outstanding.Amount);

            // share - payment * outstanding / total is never a full unit below and at most one unit above (multiplied by the total so
            // that no division rounds). Exactly one unit above happens: the units left after the cut go largest outstanding first (C13),
            // also to a loan whose exact share is whole.
            return shares.All(share =>
            {
                var deviation = share.Amount.Amount * total - payment * outstanding[share.LoanId];
                return deviation > -@case.Unit * total && deviation <= @case.Unit * total;
            });
        });

    private static List<LoanBalance> Loans(Case @case) =>
        [.. @case.OutstandingUnits.Select((units, index) => new LoanBalance(LoanId.From(new Guid(index + 1, 0, 0, new byte[8])), @case.Money(units)))];
}
