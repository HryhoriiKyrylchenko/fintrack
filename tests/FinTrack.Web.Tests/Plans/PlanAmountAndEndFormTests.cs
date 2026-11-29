using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Plans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>The "Change the amount" and "Set the end" dialogs (plan 1b step 14).</summary>
public class PlanAmountAndEndFormTests
{
    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void ANewAmount_StartsInTheCurrentMonth()
    {
        var form = Amount(Plan(validFrom: M(2026, 9)));

        form.From.ShouldBe(M(2026, 11));
    }

    [Fact]
    public void ANewAmount_ForAPlanThatStartsLater_StartsInThePlansFirstMonth() =>
        Amount(Plan(validFrom: M(2027, 2))).From.ShouldBe(M(2027, 2));

    [Fact]
    public void TheAmountRequest_HasEveryFieldExactly()
    {
        var plan = Plan(validFrom: M(2026, 9), validTo: M(2027, 3));
        var form = Amount(plan);
        form.AmountText = "450";
        form.From = M(2026, 12);
        form.Note = "Raise";

        var request = form.ToRequest();

        request.Id.ShouldBe(form.Id);
        request.Amount.ShouldBe(Money.From(450m, Currency.Pln));
        request.From.ShouldBe(M(2026, 12));
        request.OccurredOn.ShouldBe(Today);
        request.Note.ShouldBe("Raise");
    }

    [Fact]
    public void TheAmount_IsInThePlansCurrency()
    {
        var form = Amount(Plan(Car));
        form.AmountText = "12.50";

        form.ToRequest().Amount.ShouldBe(Money.From(12.5m, Currency.Eur));
    }

    [Theory]
    [InlineData(null, "input.amount_required")]
    [InlineData("x", "input.amount_invalid")]
    [InlineData("0", "money.amount_not_positive")]
    [InlineData("1.234", "money.too_many_decimals")]
    public void TheAmount_IsReadStrictly_AndMustBeAboveZero(string? text, string code)
    {
        var form = Amount(Plan());
        form.AmountText = text;

        form.Errors[PlanField.Amount].Code.ShouldBe(code);
    }

    [Theory]
    [InlineData(2026, 8, false)]
    [InlineData(2026, 9, true)]
    [InlineData(2027, 3, true)]
    [InlineData(2027, 4, false)]
    public void TheMonth_MustBeWithinThePlansMonths(int year, int month, bool valid)
    {
        var form = Amount(Plan(validFrom: M(2026, 9), validTo: M(2027, 3)));
        form.AmountText = "450";
        form.From = M(year, month);

        form.IsValid.ShouldBe(valid);
        if (!valid)
        {
            form.Errors[PlanField.From].Code.ShouldBe("plan.months_invalid");
        }
    }

    [Fact]
    public void AnyLaterMonth_IsFine_ForAPlanWithoutAnEnd()
    {
        var form = Amount(Plan(validFrom: M(2026, 9)));
        form.AmountText = "450";
        form.From = M(2035, 1);

        form.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void TheAmountsId_IsFixed_AndASendUsesIt()
    {
        var plan = Plan();
        var form = Amount(plan);
        form.AmountText = "450";

        form.ToRequest().Id.ShouldBe(form.ToRequest().Id);
        form.Id.Version.ShouldBe(7);
    }

    [Fact]
    public async Task SendingTheAmount_PostsToThePlansAmountRoute()
    {
        var plan = Plan();
        var form = Amount(plan);
        form.AmountText = "450";

        await form.SendAsync(Client(sent), Cancellation);

        var call = sent.ShouldHaveSingleItem();
        call.Uri.ShouldBe(Base + "v1/plans/" + plan.Id.ToString("D") + "/amount");
        call.Body!.ShouldContain("\"id\":\"" + form.Id.ToString("D") + "\"");
    }

    [Fact]
    public void TheAmountSummary_NamesThePlan_TheNewAmountAndTheMonth()
    {
        var form = Amount(Plan(amount: 500m, validFrom: M(2026, 9)));
        form.AmountText = "450";

        form.Summary(L).Select(line => (line.LabelKey, line.Value)).ShouldBe(
        [
            ("Plans.Summary.Plan", "Holiday: PLN\u00A0500.00 a month from September 2026"),
            ("Plans.Summary.NewAmount", "PLN\u00A0450.00"),
            ("Plans.Summary.NewAmountFrom", "November 2026"),
        ]);
    }

    [Fact]
    public void TheEnd_StartsAtTheCurrentMonth_AsTheLastMonthThatAccrues() =>
        End(Plan(validFrom: M(2026, 9))).To.ShouldBe(M(2026, 11));

    [Fact]
    public void TheEndRequest_HasEveryFieldExactly()
    {
        var form = End(Plan(validFrom: M(2026, 9)));
        form.To = M(2027, 6);
        form.Note = "Done";

        var request = form.ToRequest();

        request.Id.ShouldBe(form.Id);
        request.ValidTo.ShouldBe(M(2027, 6));
        request.OccurredOn.ShouldBe(Today);
        request.Note.ShouldBe("Done");
    }

    [Fact]
    public void NoEnd_IsARequestWithoutALastMonth()
    {
        var form = End(Plan(validFrom: M(2026, 9), validTo: M(2027, 3)));
        form.To = null;

        form.ToRequest().ValidTo.ShouldBeNull();
        form.Summary(L).Single(line => line.LabelKey == "Plans.Summary.NewEnd").Value.ShouldBe("No end");
    }

    [Theory]
    [InlineData(2026, 8, false)]
    [InlineData(2026, 9, true)]
    [InlineData(2026, 10, true)]
    public void TheEnd_CannotBeBeforeThePlansFirstMonth(int year, int month, bool valid)
    {
        var form = End(Plan(validFrom: M(2026, 9)));
        form.To = M(year, month);

        form.IsValid.ShouldBe(valid);
        if (!valid)
        {
            form.Errors[PlanField.To].Code.ShouldBe("plan.months_invalid");
        }
    }

    [Fact]
    public async Task SendingTheEnd_PostsToThePlansEndRoute()
    {
        var plan = Plan();
        await End(plan).SendAsync(Client(sent), Cancellation);

        sent.ShouldHaveSingleItem().Uri.ShouldBe(Base + "v1/plans/" + plan.Id.ToString("D") + "/end");
    }

    private static ChangePlanAmountForm Amount(PlanDto plan) => new(Row(plan, plan.BucketId == Car.Id ? Car : Holiday), Today, English);

    private static SetPlanEndForm End(PlanDto plan) => new(Row(plan), Today, English);
}
