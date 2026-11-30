using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Loans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Journal;

/// <summary>The links between the Plans, Loans and Journal screens (plan 1b step 16) and the texts of the new screens.</summary>
public sealed class JournalLinksAndTextsTests
{
    [Fact]
    public void ThePlanPage_OpensTheJournalOfThePlan()
    {
        var plan = Plan(Holiday);

        Row(plan).JournalHref.ShouldBe($"journal?planId={plan.Id:D}");
    }

    [Fact]
    public void ALoan_OpensTheJournalOfTheLoan_FromTheRowAndFromItsHistory()
    {
        var loan = new LoanDto(Guid.CreateVersion7(), Holiday.Id, null, Money.From(100m, Currency.Pln), new DateOnly(2026, 8, 1), Money.From(0m, Currency.Pln), Money.From(100m, Currency.Pln), LoanStatus.Open, null, null);

        new LoanRow(loan, new Dictionary<Guid, FinTrack.Budget.Contracts.V1.Buckets.BucketDto>()).JournalHref.ShouldBe($"journal?loanId={loan.Id:D}");
        LoanRow.JournalHrefFor(loan.Id).ShouldBe($"journal?loanId={loan.Id:D}");
    }

    public static TheoryData<string> NewKeys =>
    [
        "Overview.Limit.Caption", "Overview.Limit.Progress", "Overview.DueByPlans", "Overview.LentOut.One", "Overview.LentOut.Many", "Overview.LentOut.Link",
        "Overview.Attention.Title", "Overview.Attention.PlanShortfall", "Overview.Attention.RepaymentBehind", "Overview.Attention.LimitReached",
        "Overview.Attention.OpenPlan", "Overview.Attention.OpenLoans", "Overview.Attention.Fallback.Plan", "Overview.Attention.Fallback.Loan", "Overview.Attention.Partial",
        "Journal.NoMoneyMoved", "Journal.Line.PlanCreated", "Journal.Line.PlanAmountChanged", "Journal.Line.PlanEnd", "Journal.Line.PlanNoEnd", "Journal.Line.Pause",
        "Journal.Line.ShortfallWaived", "Journal.Line.LimitSet", "Journal.Line.LimitRemoved", "Journal.Line.RepaymentPlan", "Journal.ForLoanFrom", "Journal.TowardsPlan",
        "Journal.ReverseDefinitionTitle", "Journal.ReverseDefinitionText", "Journal.Filter.PlanChip", "Journal.Filter.LoanChip", "Journal.Filter.PlanGeneric",
        "Journal.Filter.LoanGeneric", "Journal.Filter.ShowDefinitions", "Journal.AllHidden.Title", "Journal.AllHidden.More", "Journal.AllHidden.NoMore",
        "Plans.ShowInJournal", "Loans.OpenInJournal", "Journal.Filter.Remove", "Journal.TowardsPlanNamed", "Overview.LentOut.LinkNamed",
    ];

    [Theory]
    [MemberData(nameof(NewKeys))]
    public void EveryNewText_Exists(string key)
    {
        L[key].ResourceNotFound.ShouldBeFalse();
        L[key].Value.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void TheOverdueText_SaysItCountsMonthsBeforeTheCurrentOne() =>
        L["Overview.Attention.RepaymentBehind"].Value.ShouldContain("months before this one");
}
