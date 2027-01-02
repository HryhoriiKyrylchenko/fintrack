using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Forms;
using FinTrack.Web.Loans;
using FinTrack.Web.Tests.Plans;

namespace FinTrack.Web.Tests.Loans;

/// <summary>"Repay all loans of &lt;bucket&gt;" on the Loans screen (plan 2 step 13): who gets the action, and where it leads.</summary>
public class RepayAllActionTests
{
    private static readonly DateOnly Today = PlanTestSupport.Today;
    private static readonly BucketDto Cushion = PlanTestSupport.Bucket("Cushion", Currency.Pln);
    private static readonly BucketDto Car = PlanTestSupport.Bucket("Car", Currency.Pln);
    private static readonly BucketDto Old = PlanTestSupport.Bucket("Old", Currency.Pln) with { Status = BucketStatus.Archived };

    private static readonly IReadOnlyDictionary<Guid, BucketDto> Buckets =
        new[] { Cushion, Car, Old }.ToDictionary(bucket => bucket.Id);

    private static LoanDto Loan(BucketDto lender, decimal principal, decimal repaid, LoanStatus status = LoanStatus.Open) =>
        new(Guid.CreateVersion7(), lender.Id, null, Money.From(principal, lender.Currency), Today.AddDays(-5), Money.From(repaid, lender.Currency),
            Money.From(principal - repaid, lender.Currency), status, status == LoanStatus.Closed ? Today : null, null);

    private static IReadOnlyList<LoanRow> Rows(params LoanDto[] loans) => LoanRow.Order(loans, Buckets);

    [Fact]
    public void ALenderWithTwoOpenLoans_GetsTheAction_WithTheSumOfTheApisOutstandingAmounts()
    {
        var actions = RepayAllAction.For(Rows(Loan(Cushion, 1000m, 250m), Loan(Cushion, 500m, 0m)), Buckets);

        var action = actions.ShouldHaveSingleItem();
        action.Lender.Id.ShouldBe(Cushion.Id);
        action.Total.ShouldBe(Money.From(1250m, Currency.Pln));
    }

    [Fact]
    public void TheAddress_CarriesTheLender_TheInvariantAmount_AndOutsideMoney()
    {
        var current = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
        try
        {
            var action = RepayAllAction.For(Rows(Loan(Cushion, 1000.50m, 0m), Loan(Cushion, 500m, 0m)), Buckets).Single();

            action.Href.ShouldBe(new FormLink($"allocate?lender={Cushion.Id:D}&amount=1500.50&source=outside"));
        }
        finally
        {
            CultureInfo.CurrentCulture = current;
        }
    }

    [Fact]
    public void ALenderWithOneOpenLoan_HasRepayInstead_AndGetsNoAction()
    {
        RepayAllAction.For(Rows(Loan(Cushion, 1000m, 0m), Loan(Car, 500m, 0m)), Buckets).ShouldBeEmpty();
    }

    [Fact]
    public void ClosedLoans_AreNotCounted()
    {
        RepayAllAction.For(Rows(Loan(Cushion, 1000m, 0m), Loan(Cushion, 500m, 500m, LoanStatus.Closed)), Buckets).ShouldBeEmpty();
    }

    [Fact]
    public void AnArchivedLender_AndAnUnknownOne_GetNoAction()
    {
        var unknown = Loan(Cushion, 10m, 0m) with { LenderBucketId = Guid.CreateVersion7() };

        RepayAllAction.For(Rows(Loan(Old, 100m, 0m), Loan(Old, 50m, 0m), unknown, unknown with { Id = Guid.CreateVersion7() }), Buckets).ShouldBeEmpty();
    }

    [Fact]
    public void EachLender_GetsItsOwnAction_InTheOrderOfTheirFirstLoans()
    {
        var actions = RepayAllAction.For(Rows(Loan(Car, 100m, 0m), Loan(Cushion, 100m, 0m), Loan(Car, 100m, 0m), Loan(Cushion, 100m, 0m)), Buckets);

        actions.Select(action => action.Lender.Id).ShouldBe([Car.Id, Cushion.Id]);
    }

    [Fact]
    public void TheTexts_NameTheLender_AndTheTotal()
    {
        var action = RepayAllAction.For(Rows(Loan(Cushion, 1000m, 0m), Loan(Cushion, 500m, 0m)), Buckets).Single();

        action.Text(PlanTestSupport.L).ShouldBe("Repay all loans of Cushion");
        action.NamedText(PlanTestSupport.L, CultureInfo.GetCultureInfo("en-US")).ShouldBe("Repay all loans of Cushion, PLN\u00A01,500.00 still owed");
    }
}
