using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Forms;
using FinTrack.Web.Entries;
using static FinTrack.Web.Tests.Allocations.AllocationTestSupport;

namespace FinTrack.Web.Tests.Entries;

/// <summary>
/// "Split the payment instead" (plan 1b step 18, B4): a repayment above what its loan owes links to the allocation form with the source,
/// the amount (invariant decimal), the loan and the date carried over; the form keeps no state of its own about it.
/// </summary>
public class AllocateLinkTests
{
    private static EntryFormModel Repay(string amount, string? source)
    {
        var form = EntryFormModel.Create(EntryKind.Repay, AllBuckets, Currency.Pln, Today, Polish, AllLoans, AllPlans);
        form.LoanKey = CarLoan.Id.ToString();
        form.SourceKey = source;
        form.AmountText = amount;
        return form;
    }

    [Fact]
    public void AboveWhatTheLoanOwes_TheLinkCarriesTheSourceAmountLoanAndDate()
    {
        var form = Repay("1 500,50", Cushion.Id.ToString());
        form.OccurredOn = new DateOnly(2026, 11, 20);

        form.AllocateHref.ShouldBe(new FormLink($"allocate?source={Cushion.Id}&amount=1500.50&loan={CarLoan.Id}&date=2026-11-20"));
    }

    [Fact]
    public void FromOutside_AndFromUnallocated_TheSourceKeyIsEscaped()
    {
        Repay("500", EntryFormModel.OutsideKey).AllocateHref.ShouldBe(new FormLink($"allocate?source=outside&amount=500.00&loan={CarLoan.Id}&date=2026-11-29"));
        Repay("500", "unallocated:PLN").AllocateHref.ShouldBe(new FormLink($"allocate?source=unallocated%3APLN&amount=500.00&loan={CarLoan.Id}&date=2026-11-29"));
    }

    [Fact]
    public void WithoutASourceYet_TheLinkLeavesItOut()
    {
        Repay("500", null).AllocateHref.ShouldBe(new FormLink($"allocate?amount=500.00&loan={CarLoan.Id}&date=2026-11-29"));
    }

    [Theory]
    [InlineData("400")]
    [InlineData("1")]
    [InlineData("abc")]
    [InlineData("")]
    public void WhenTheAmountIsNotAboveWhatTheLoanOwes_ThereIsNoLink(string amount) =>
        Repay(amount, EntryFormModel.OutsideKey).AllocateHref.ShouldBeNull();

    [Fact]
    public void OnlyARepaymentOffersTheLink()
    {
        var form = EntryFormModel.Create(EntryKind.Deposit, AllBuckets, Currency.Pln, Today, Polish, AllLoans, AllPlans);
        form.AmountText = "99999";

        form.AllocateHref.ShouldBeNull();
        form.AllocateHrefAfterRefusal.ShouldBeNull();
    }

    [Fact]
    public void AfterTheServerRefusedAnAmountTheFormAccepted_TheLinkIsStillBuilt()
    {
        var form = Repay("400", EntryFormModel.OutsideKey);

        form.AllocateHref.ShouldBeNull();
        form.AllocateHrefAfterRefusal.ShouldBe(new FormLink($"allocate?source=outside&amount=400.00&loan={CarLoan.Id}&date=2026-11-29"));
    }

    [Fact]
    public void WithoutALoan_ThereIsNoLink()
    {
        var form = EntryFormModel.Create(EntryKind.Repay, AllBuckets, Currency.Pln, Today, Polish, AllLoans, AllPlans);
        form.AmountText = "500";

        form.AllocateHref.ShouldBeNull();
        form.AllocateHrefAfterRefusal.ShouldBeNull();
    }

    [Fact]
    public void TheLinkIsAFormTheAllocationPageReadsBack()
    {
        var form = Repay("1 500,50", Cushion.Id.ToString());
        form.OccurredOn = new DateOnly(2026, 11, 20);
        var href = form.AllocateHref!.Value.From("loans");
        var query = System.Web.HttpUtility.ParseQueryString(href[(href.IndexOf('?') + 1)..]);

        var model = Model();
        model.Preselect(query["source"], query["amount"], query["loan"], query["date"]);

        model.SourceKey.ShouldBe(Cushion.Id.ToString());
        model.AmountText.ShouldBe("1500,50");
        model.Lines[0].TargetKey.ShouldBe(LoanKey(CarLoan));
        model.Lines[0].AmountText.ShouldBe("1500,50");
        model.OccurredOn.ShouldBe(new DateOnly(2026, 11, 20));
    }
}
