using System.Globalization;
using System.Net;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Api;
using FinTrack.Web.Formatting;
using FinTrack.Web.Loans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Loans;

/// <summary>
/// The repayment plan on a loan (plan 1b step 15, B13): the form's defaults and rules, its exact request, the summary, the plan's
/// words on the Loans screen and the client's route.
/// </summary>
public class RepaymentPlanFormTests
{
    private static readonly DateOnly BorrowedOn = new(2026, 8, 14);
    private static readonly BucketDto Cushion = Bucket("Cushion", Currency.Pln);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void WithoutAPlan_TheAmountIsEmpty_AndTheFirstMonthIsTheCurrentOne()
    {
        var form = Form(plan: null);

        form.AmountText.ShouldBeNull();
        form.From.ShouldBe(M(2026, 11));
        form.CurrentMonth.ShouldBe(M(2026, 11));
        form.BorrowMonth.ShouldBe(M(2026, 8));
    }

    [Fact]
    public void WithAPlan_TheAmountIsPrefilledInTheOwnersFormat()
    {
        var form = Form(new RepaymentPlanDto(Pln(250m), M(2026, 9), Pln(750m), Pln(0m)), Polish);

        form.AmountText.ShouldBe("250,00");
        form.From.ShouldBe(M(2026, 11));
    }

    [Fact]
    public void TheRequest_CarriesTheAmountTheMonthTodayTheNoteAndTheFormsId()
    {
        var form = Form(plan: null);
        form.AmountText = "250";
        form.From = M(2026, 10);
        form.Note = "Paid from salary";

        var request = form.ToRequest();

        request.ShouldBe(new SetRepaymentPlanRequest(form.Id, Pln(250m), M(2026, 10), Today, "Paid from salary"));
        form.ToRequest().Id.ShouldBe(form.Id);
        form.Id.Version.ShouldBe(7);
        Form(plan: null).Id.ShouldNotBe(form.Id);
    }

    [Fact]
    public void AFirstMonthBeforeTheBorrowsMonth_IsRefused_AndTheBorrowsMonthIsNot()
    {
        var form = Form(plan: null);
        form.AmountText = "250";

        form.From = M(2026, 7);
        form.Errors[RepaymentPlanForm.FromField].Code.ShouldBe("plan.months_invalid");

        form.From = M(2026, 8);
        form.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void TheSameAmountFromTheCurrentMonth_IsRefused_ButAnotherAmountOrAnotherMonthIsNot()
    {
        var plan = new RepaymentPlanDto(Pln(250m), M(2026, 9), Pln(750m), Pln(0m));
        var form = Form(plan);

        form.Errors[RepaymentPlanForm.AmountField].Code.ShouldBe("input.repayment_plan_unchanged");

        form.AmountText = "200";
        form.IsValid.ShouldBeTrue();

        form.AmountText = "250";
        form.From = M(2026, 12);
        form.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void AScheduleThatStartsLater_IsNotInForce_SoTheSameAmountFromTheCurrentMonthIsAChange()
    {
        var form = Form(new RepaymentPlanDto(Pln(50m), M(2027, 1), Pln(0m), Pln(0m)));

        form.AmountText.ShouldBe("50.00");
        form.From.ShouldBe(M(2026, 11));
        form.IsValid.ShouldBeTrue();
        form.ToRequest().From.ShouldBe(M(2026, 11));
    }

    [Theory]
    [InlineData(null, "input.amount_required")]
    [InlineData("abc", "input.amount_invalid")]
    [InlineData("0", "money.amount_not_positive")]
    [InlineData("10.005", "money.too_many_decimals")]
    public void ABadAmount_IsRefused_BeforeSending(string? text, string code)
    {
        var form = Form(plan: null);
        form.AmountText = text;

        form.Errors[RepaymentPlanForm.AmountField].Code.ShouldBe(code);
        form.Check().Request.ShouldBeNull();
    }

    [Fact]
    public void ANoteTheServerWouldRefuse_IsRefused()
    {
        var form = Form(plan: null);
        form.AmountText = "250";
        form.Note = new string('x', 501);

        form.Errors[RepaymentPlanForm.NoteField].Code.ShouldBe("input.note_invalid");
    }

    [Fact]
    public void TheSummary_NamesTheLoan_TheAmount_TheMonth_AndTheNote()
    {
        var form = Form(plan: null);
        form.AmountText = "250";
        form.Note = "Monthly";

        var lines = form.Summary(L);

        lines.Select(line => line.LabelKey).ShouldBe(["Loans.Plan.Summary.Loan", "Loans.Plan.Summary.Amount", "Loans.Plan.Summary.From", "Loans.Plan.Summary.Note"]);
        lines[0].Value.ShouldBe(form.Row.Describe(L, English));
        lines[1].Value.ShouldBe(MoneyFormatter.Format(Pln(250m), English));
        lines[2].Value.ShouldBe(MonthText.Format(M(2026, 11), English));
        lines[3].Value.ShouldBe("Monthly");
        lines.ShouldAllBe(line => !L[line.LabelKey].ResourceNotFound);
    }

    [Fact]
    public void ThePlanOnTheLoansScreen_SaysWhatIsRepaid_WhatWasExpected_AndWhenItIsBehind()
    {
        var behind = new LoanRow(Loan(new RepaymentPlanDto(Pln(250m), M(2026, 9), Pln(750m), Pln(200m))), Buckets());
        var onTrack = new LoanRow(Loan(new RepaymentPlanDto(Pln(250m), M(2026, 9), Pln(750m), Pln(0m))), Buckets());
        var none = new LoanRow(Loan(null), Buckets());

        behind.PlanText(L, English).ShouldBe("Repaying " + MoneyFormatter.Format(Pln(250m), English) + " a month from September 2026");
        behind.ExpectedText(L, English).ShouldBe("Expected by now: " + MoneyFormatter.Format(Pln(750m), English));
        behind.IsBehind.ShouldBeTrue();
        onTrack.IsBehind.ShouldBeFalse();
        none.IsBehind.ShouldBeFalse();
        none.PlanText(L, English).ShouldBeNull();
        none.ExpectedText(L, English).ShouldBeNull();
    }

    [Fact]
    public void ThePlanCanBeSet_OnlyOnAnOpenLoan()
    {
        new LoanRow(Loan(null), Buckets()).CanSetRepaymentPlan.ShouldBeTrue();
        new LoanRow(Loan(null) with { Status = LoanStatus.Closed }, Buckets()).CanSetRepaymentPlan.ShouldBeFalse();
    }

    [Fact]
    public async Task Send_PostsToTheLoansRepaymentPlanRoute()
    {
        var sent = new List<(HttpMethod Method, string Uri, string? Body)>();
        var form = Form(plan: null);
        form.AmountText = "250";

        var result = await form.SendAsync(new LoansClient(new ApiClient(new HttpClient(new Recorder(sent)) { BaseAddress = new Uri(Base) })), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/loans/" + form.Row.Loan.Id.ToString("D") + "/repayment-plan",
            "{\"id\":\"" + form.Id.ToString("D") + "\",\"amount\":{\"amount\":\"250.00\",\"currency\":\"PLN\"},\"from\":\"2026-11\",\"occurredOn\":\"2026-11-29\",\"note\":null,\"tags\":null}"));
    }

    private static RepaymentPlanForm Form(RepaymentPlanDto? plan, CultureInfo? culture = null) =>
        new(new LoanRow(Loan(plan), Buckets()), Today, culture ?? English);

    private static LoanDto Loan(RepaymentPlanDto? plan) =>
        new(Guid.CreateVersion7(), Cushion.Id, null, Pln(1200m), BorrowedOn, Pln(0m), Pln(1200m), LoanStatus.Open, null, null, plan);

    private static Dictionary<Guid, BucketDto> Buckets() => new() { [Cushion.Id] = Cushion };

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private sealed class Recorder(List<(HttpMethod, string, string?)> sent) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            sent.Add((request.Method, request.RequestUri!.ToString(), request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
