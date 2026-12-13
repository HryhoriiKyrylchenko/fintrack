using FinTrack.Budget.Domain.Loans;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Domain.Tests.Repayments;

/// <summary>
/// The distribution of one payment over a lender's open loans (plan 2 C13, step 12) by example: shares proportional to the outstanding
/// principals, cut toward zero at the currency's precision, the remaining minor units one at a time to the largest outstanding first
/// (at equal outstanding, the input order); bugs throw. (The rule to skip a loan already at its outstanding never fires with a payment up
/// to the total, so no example can build it.)
/// </summary>
public class ProportionalRepaymentTests
{
    private static readonly LoanId First = LoanId.From(Guid.CreateVersion7());
    private static readonly LoanId Second = LoanId.From(Guid.CreateVersion7());
    private static readonly LoanId Third = LoanId.From(Guid.CreateVersion7());

    [Fact]
    public void ThreeLoansOfOne_AndAPaymentOfTwoNinetyNine_GetOneOneAndNinetyNineCents()
    {
        // Plain Money.Split would give 1.01, 0.99, 0.99: more than the first loan owes.
        var shares = ProportionalRepayment.Distribute(Pln(2.99m), [Open(First, 1m), Open(Second, 1m), Open(Third, 1m)]);

        Amounts(shares).ShouldBe([1.00m, 1.00m, 0.99m]);
        shares.Select(share => share.LoanId).ShouldBe([First, Second, Third]);
    }

    [Fact]
    public void ARowSevenPayment_IsSplitByTheOutstandingPrincipals_LargestFirst()
    {
        var shares = ProportionalRepayment.Distribute(Pln(1000m), [Open(Second, 500m), Open(First, 1500m)]);

        shares.Select(share => (share.LoanId, share.Amount)).ShouldBe([(First, Pln(750m)), (Second, Pln(250m))]);
    }

    [Fact]
    public void AZeroPayment_GivesEveryLoanZero()
    {
        var shares = ProportionalRepayment.Distribute(Pln(0m), [Open(First, 10m), Open(Second, 20m)]);

        shares.Select(share => share.LoanId).ShouldBe([Second, First]);
        shares.ShouldAllBe(share => share.Amount == Pln(0m));
    }

    [Fact]
    public void ThePaymentOfTheWholeOutstanding_RepaysEveryLoanInFull()
    {
        var shares = ProportionalRepayment.Distribute(Pln(33.33m), [Open(First, 10.01m), Open(Second, 20.02m), Open(Third, 3.30m)]);

        shares.Select(share => (share.LoanId, share.Amount)).ShouldBe([(Second, Pln(20.02m)), (First, Pln(10.01m)), (Third, Pln(3.30m))]);
    }

    [Fact]
    public void OneLoan_GetsTheWholePayment() =>
        ProportionalRepayment.Distribute(Pln(12.34m), [Open(First, 50m)]).Select(share => share.Amount).ShouldBe([Pln(12.34m)]);

    [Fact]
    public void AtEqualOutstanding_TheInputOrderDecidesWhoGetsTheExtraMinorUnit()
    {
        var shares = ProportionalRepayment.Distribute(Pln(0.01m), [Open(Third, 5m), Open(First, 5m), Open(Second, 5m)]);

        shares.Select(share => (share.LoanId, share.Amount)).ShouldBe([(Third, Pln(0.01m)), (First, Pln(0m)), (Second, Pln(0m))]);
    }

    [Fact]
    public void TheLargerOutstanding_GetsTheRemainingMinorUnitFirst()
    {
        // Exact shares 0.3333.. and 0.6666..: cut to 0.33 and 0.66; the cent left goes to the larger loan.
        var shares = ProportionalRepayment.Distribute(Pln(1m), [Open(First, 1m), Open(Second, 2m)]);

        shares.Select(share => (share.LoanId, share.Amount)).ShouldBe([(Second, Pln(0.67m)), (First, Pln(0.33m))]);
    }

    [Fact]
    public void AShareThatIsAnExactMultipleOfTheMinorUnit_NeedsNoExtraUnit()
    {
        var shares = ProportionalRepayment.Distribute(Pln(0.99m), [Open(First, 1m), Open(Second, 2m)]);

        shares.Select(share => (share.LoanId, share.Amount)).ShouldBe([(Second, Pln(0.66m)), (First, Pln(0.33m))]);
    }

    [Fact]
    public void TheRemainingMinorUnit_GoesToTheLargestOutstanding_EvenWhenItsExactShareIsWhole()
    {
        // Exact shares 0.03, 0.01, 0.005 and 0.005: cut to 0.03, 0.01, 0.00 and 0.00; C13 gives the cent left to the largest outstanding,
        // so its share is exactly one minor unit above its exact share (the property tests allow at most one).
        var fourth = LoanId.From(Guid.CreateVersion7());
        var shares = ProportionalRepayment.Distribute(
            Pln(0.05m),
            [Open(First, 0.06m), Open(Second, 0.02m), Open(Third, 0.01m), Open(fourth, 0.01m)]);

        shares.Select(share => (share.LoanId, share.Amount))
            .ShouldBe([(First, Pln(0.04m)), (Second, Pln(0.01m)), (Third, Pln(0m)), (fourth, Pln(0m))]);
    }

    [Fact]
    public void ANegativePayment_Throws() =>
        Should.Throw<ArgumentException>(() => ProportionalRepayment.Distribute(Pln(-0.01m), [Open(First, 5m)]));

    [Fact]
    public void APaymentAboveTheTotalOutstanding_Throws() =>
        Should.Throw<ArgumentException>(() => ProportionalRepayment.Distribute(Pln(10.01m), [Open(First, 5m), Open(Second, 5m)]));

    [Fact]
    public void NoLoans_Throws() =>
        Should.Throw<ArgumentException>(() => ProportionalRepayment.Distribute(Pln(1m), []));

    [Fact]
    public void AnOutstandingNotAboveZero_Throws()
    {
        Should.Throw<ArgumentException>(() => ProportionalRepayment.Distribute(Pln(1m), [Open(First, 0m), Open(Second, 5m)]));
        Should.Throw<ArgumentException>(() => ProportionalRepayment.Distribute(Pln(0m), [Open(First, -1m)]));
    }

    [Fact]
    public void AnotherCurrency_Throws() =>
        Should.Throw<CurrencyMismatchException>(() =>
            ProportionalRepayment.Distribute(Pln(1m), [Open(First, 5m), new LoanBalance(Second, Money.From(5m, Currency.Eur))]));

    [Fact]
    public void ANullArgument_Throws()
    {
        Should.Throw<ArgumentNullException>(() => ProportionalRepayment.Distribute(null!, [Open(First, 5m)]));
        Should.Throw<ArgumentNullException>(() => ProportionalRepayment.Distribute(Pln(1m), null!));
    }

    private static LoanBalance Open(LoanId loan, decimal outstanding) => new(loan, Pln(outstanding));

    private static decimal[] Amounts(IReadOnlyList<LoanShare> shares) => [.. shares.Select(share => share.Amount.Amount)];

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
