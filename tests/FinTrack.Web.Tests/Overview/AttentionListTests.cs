using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Forms;
using FinTrack.Web.Overview;
using MudBlazor;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Overview;

/// <summary>
/// "Needs attention" on the Overview (plan 1b step 16): one line per item from the Api in its order, naming the plan or loan as
/// the other screens do, a link to it, one action where the kind has one, and bucket names when the plan or loan could not be read.
/// </summary>
public sealed class AttentionListTests
{
    private static readonly BucketDto Lender = Bucket("Cushion", Currency.Pln);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private static BucketSummaryDto Summary(BucketDto bucket) =>
        new(bucket.Id, bucket.Name, bucket.Currency, BucketKind.Savings, null, BucketSystemRole.None, Pln(0m), Pln(0m), Pln(0m))
        { DueByPlans = Pln(0m), Shortfall = Pln(0m) };

    private static AttentionItemDto PlanItem(AttentionKind kind, PlanDto plan, decimal amount, YearMonth since) =>
        new(kind, plan.BucketId, plan.Id, null, Pln(amount), since);

    private static LoanDto Loan(Guid lender, Guid? to = null) =>
        new(Guid.CreateVersion7(), lender, to, Pln(1000m), new DateOnly(2026, 8, 20), Pln(0m), Pln(1000m), LoanStatus.Open, null, null);

    private static AttentionItemDto LoanItem(LoanDto loan, decimal amount, YearMonth since) =>
        new(AttentionKind.RepaymentBehind, loan.LenderBucketId, null, loan.Id, Pln(amount), since);

    private static AttentionList Build(
        IReadOnlyList<AttentionItemDto> items,
        IReadOnlyList<PlanDto>? plans,
        IReadOnlyList<LoanDto>? loans,
        IReadOnlyList<BucketDto>? buckets) =>
        AttentionList.From(items, [Summary(Holiday), Summary(Lender)], plans, loans, buckets);

    [Fact]
    public void ShortfallLimitAndLoanItems_ReadFromOneTemplateEach_NamedAsTheOtherScreensName()
    {
        var plan = Plan(Holiday, amount: 500m, validFrom: M(2026, 8));
        var loan = Loan(Lender.Id);
        var list = Build(
            [PlanItem(AttentionKind.PlanShortfall, plan, 200m, M(2026, 9)), LoanItem(loan, 150m, M(2026, 10)), PlanItem(AttentionKind.LimitReached, plan, 5000m, M(2026, 11))],
            [plan], [loan], [Holiday, Lender]);

        list.Items.Select(item => item.Text(L, English)).ShouldBe(
        [
            "Holiday: PLN\u00A0500.00 a month from August 2026: shortfall of PLN\u00A0200.00 since September 2026",
            "Cushion \u2192 Outside the app: PLN\u00A01,000.00, 8/20/2026: PLN\u00A0150.00 overdue from months before this one, since October 2026",
            "Holiday: PLN\u00A0500.00 a month from August 2026: goal reached, at its limit of PLN\u00A05,000.00 since November 2026; consider ending the plan",
        ]);
        list.UsesFallbackNames.ShouldBeFalse();
        list.IsEmpty.ShouldBeFalse();
    }

    [Fact]
    public void TheItems_KeepTheApisOrder()
    {
        var first = Plan(Holiday);
        var second = Plan(Holiday, amount: 100m);
        var list = Build(
            [PlanItem(AttentionKind.LimitReached, second, 1m, M(2026, 1)), PlanItem(AttentionKind.PlanShortfall, first, 1m, M(2026, 5))],
            [first, second], [], [Holiday]);

        list.Items.Select(item => item.Kind).ShouldBe([AttentionKind.LimitReached, AttentionKind.PlanShortfall]);
    }

    [Fact]
    public void APlanItem_LinksToItsPlan_AndOnlyAShortfallOffersToContribute()
    {
        var plan = Plan(Holiday);
        var list = Build(
            [PlanItem(AttentionKind.PlanShortfall, plan, 10m, M(2026, 9)), PlanItem(AttentionKind.LimitReached, plan, 10m, M(2026, 9))],
            [plan], [], [Holiday]);

        var shortfall = list.Items[0];
        shortfall.LinkHref.ShouldBe($"plans/{plan.Id:D}");
        shortfall.LinkTextKey.ShouldBe("Overview.Attention.OpenPlan");
        shortfall.ActionHref.ShouldBe(new FormLink($"entries/new?kind=deposit&bucket={Holiday.Id:D}&plan={plan.Id:D}"));
        shortfall.ActionTextKey.ShouldBe("Plans.Action.Contribute");
        shortfall.ActionHref.ShouldBe(Row(plan).ContributeHref);

        var reached = list.Items[1];
        reached.LinkHref.ShouldBe($"plans/{plan.Id:D}");
        reached.ActionHref.ShouldBeNull();
        reached.ActionTextKey.ShouldBeNull();
    }

    [Fact]
    public void ALoanItem_LinksToTheLoans_NotToAPlan_AndOffersToRepay()
    {
        var loan = Loan(Lender.Id);
        var item = Build([LoanItem(loan, 10m, M(2026, 9))], [], [loan], [Lender]).Items.ShouldHaveSingleItem();

        item.LinkHref.ShouldBe("loans");
        item.LinkTextKey.ShouldBe("Overview.Attention.OpenLoans");
        item.ActionHref.ShouldBe(new FormLink($"entries/new?kind=repay&loan={loan.Id:D}"));
        item.ActionTextKey.ShouldBe("Loans.Repay");
    }

    [Fact]
    public void WarningsAndTheGoal_AreToldApartByIconAndColour()
    {
        var plan = Plan(Holiday);
        var loan = Loan(Lender.Id);
        var list = Build(
            [PlanItem(AttentionKind.PlanShortfall, plan, 1m, M(2026, 9)), LoanItem(loan, 1m, M(2026, 9)), PlanItem(AttentionKind.LimitReached, plan, 1m, M(2026, 9))],
            [plan], [loan], [Holiday, Lender]);

        list.Items[0].Icon.ShouldBe(Icons.Material.Outlined.WarningAmber);
        list.Items[0].Color.ShouldBe(Color.Warning);
        list.Items[1].Icon.ShouldBe(Icons.Material.Outlined.WarningAmber);
        list.Items[1].Color.ShouldBe(Color.Warning);
        list.Items[2].Icon.ShouldBe(Icons.Material.Outlined.Flag);
        list.Items[2].Color.ShouldBe(Color.Success);
    }

    [Fact]
    public void WhenThePlansCannotBeRead_APlanIsNamedByItsBucket_AndTheListSaysSo()
    {
        var plan = Plan(Holiday);
        var list = Build([PlanItem(AttentionKind.PlanShortfall, plan, 10m, M(2026, 9))], null, [], [Holiday]);

        list.Items[0].Text(L, English).ShouldBe("A plan of Holiday: shortfall of PLN\u00A010.00 since September 2026");
        list.UsesFallbackNames.ShouldBeTrue();
        list.Items[0].LinkHref.ShouldBe($"plans/{plan.Id:D}");
        list.Items[0].ActionHref.ShouldNotBeNull();
    }

    [Fact]
    public void WhenTheLoansCannotBeRead_ALoanIsNamedByItsLender()
    {
        var loan = Loan(Lender.Id);
        var list = Build([LoanItem(loan, 10m, M(2026, 9))], [], null, [Lender]);

        list.Items[0].Text(L, English).ShouldBe("A loan from Cushion: PLN\u00A010.00 overdue from months before this one, since September 2026");
        list.UsesFallbackNames.ShouldBeTrue();
    }

    [Fact]
    public void WhenTheBucketsCannotBeRead_BothFallBack_NamedFromTheOverviewsOwnBuckets()
    {
        var plan = Plan(Holiday);
        var loan = Loan(Lender.Id);
        var list = Build([PlanItem(AttentionKind.PlanShortfall, plan, 10m, M(2026, 9)), LoanItem(loan, 10m, M(2026, 9))], [plan], [loan], null);

        list.Items[0].Text(L, English).ShouldStartWith("A plan of Holiday:");
        list.Items[1].Text(L, English).ShouldStartWith("A loan from Cushion:");
        list.UsesFallbackNames.ShouldBeTrue();
    }

    [Fact]
    public void APlanTheListDoesNotHold_FallsBack_WhileAnotherItemStillReadsInFull()
    {
        var known = Plan(Holiday);
        var missing = Plan(Holiday, amount: 70m);
        var list = Build(
            [PlanItem(AttentionKind.PlanShortfall, known, 10m, M(2026, 9)), PlanItem(AttentionKind.PlanShortfall, missing, 10m, M(2026, 9))],
            [known], [], [Holiday]);

        list.Items[0].IsFallback.ShouldBeFalse();
        list.Items[1].IsFallback.ShouldBeTrue();
        list.UsesFallbackNames.ShouldBeTrue();
    }

    [Fact]
    public void ABucketTheOverviewDoesNotHave_IsAnUnknownBucket()
    {
        var plan = Plan(Car);
        var list = AttentionList.From([PlanItem(AttentionKind.PlanShortfall, plan, 10m, M(2026, 9))], [], null, null, null);

        list.Items[0].Text(L, English).ShouldStartWith("A plan of Unknown bucket:");
    }

    [Fact]
    public void NoItems_IsAnEmptyList_AndNeedsNoFallback()
    {
        var list = Build([], null, null, null);

        list.IsEmpty.ShouldBeTrue();
        list.UsesFallbackNames.ShouldBeFalse();
    }
}
