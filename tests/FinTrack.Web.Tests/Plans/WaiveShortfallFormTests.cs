using System.Globalization;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Plans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>The "Waive the shortfall" dialog (plan 1b step 14, DESIGN 9): the whole shortfall as the default, at most the shortfall, a required reason, and a confirmation naming the plan and the amount.</summary>
public class WaiveShortfallFormTests
{
    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("en-US", "125.50")]
    [InlineData("pl-PL", "125,50")]
    public void TheAmount_StartsAsTheWholeShortfall_InTheOwnersSpelling(string locale, string expected) =>
        new WaiveShortfallForm(Row(Plan(shortfall: 125.5m)), Today, CultureInfo.GetCultureInfo(locale)).AmountText.ShouldBe(expected);

    [Fact]
    public void AValidForm_BuildsTheRequest_WithEveryField()
    {
        var form = Form(shortfall: 125.5m);
        form.AmountText = "100";
        form.Note = "Agreed with the bank";

        var request = form.ToRequest();

        request.Id.ShouldBe(form.Id);
        request.Amount.ShouldBe(Money.From(100m, Currency.Pln));
        request.OccurredOn.ShouldBe(Today);
        request.Note.ShouldBe("Agreed with the bank");
        request.Tags.ShouldBeNull();
        form.Id.Version.ShouldBe(7);
        form.ToRequest().Id.ShouldBe(request.Id);
    }

    [Fact]
    public void TheWholeShortfall_CanBeWaived_AndNotACentMore()
    {
        var form = Form(shortfall: 125.5m);
        form.Note = "Agreed";
        form.IsValid.ShouldBeTrue();

        form.AmountText = "125.51";

        form.Errors.Keys.ShouldBe([PlanField.Amount]);
        form.Errors[PlanField.Amount].Code.ShouldBe("plan.waiver_exceeds_shortfall");
    }

    [Fact]
    public void WithoutAReason_ItIsRefused_WhateverTheAmount()
    {
        var form = Form(shortfall: 125.5m);

        form.Errors.Keys.ShouldBe([PlanField.Note]);
        form.Errors[PlanField.Note].Code.ShouldBe("input.reason_required");

        form.Note = string.Empty;
        form.Errors[PlanField.Note].Code.ShouldBe("input.reason_required");
    }

    [Fact]
    public void AReasonTheServerWouldRefuse_IsRefusedHere()
    {
        var form = Form(shortfall: 125.5m);
        form.Note = "padded ";

        form.Errors[PlanField.Note].Code.ShouldBe("input.note_invalid");
    }

    [Theory]
    [InlineData(null, "input.amount_required")]
    [InlineData("x", "input.amount_invalid")]
    [InlineData("0", "money.amount_not_positive")]
    [InlineData("-1", "money.amount_not_positive")]
    [InlineData("1.234", "money.too_many_decimals")]
    public void TheAmount_IsReadStrictly_AndMustBeAboveZero(string? text, string code)
    {
        var form = Form(shortfall: 125.5m);
        form.Note = "Agreed";
        form.AmountText = text;

        form.Errors[PlanField.Amount].Code.ShouldBe(code);
    }

    [Fact]
    public void TheAmountsHelp_NamesTheShortfall_AsTheMaximum()
    {
        L["Plans.Field.WaiveAmount.Help", FinTrack.Web.Formatting.MoneyFormatter.Format(Money.From(125.5m, Currency.Pln), English)].Value
            .ShouldBe("At most PLN\u00A0125.50, the shortfall today.");
    }

    [Fact]
    public void TheConfirmation_NamesThePlanAndTheAmount_AndSaysNoMoneyMoves()
    {
        var form = Form(shortfall: 125.5m);
        form.AmountText = "100";
        form.Note = "Agreed";

        form.SummaryTitle(L).ShouldBe("Waive PLN\u00A0100.00 of the shortfall of Holiday: PLN\u00A0500.00 a month from November 2026?");
        form.SummaryNote(L)!.ShouldStartWith("No money moves.");
        form.Summary(L).Select(line => (line.LabelKey, line.Value)).ShouldBe(
        [
            ("Plans.Summary.Plan", "Holiday: PLN\u00A0500.00 a month from November 2026"),
            ("Plans.Summary.Waived", "PLN\u00A0100.00"),
            ("Plans.Summary.Reason", "Agreed"),
        ]);
    }

    [Fact]
    public async Task Send_PostsToThePlansWaiversRoute()
    {
        var plan = Plan(shortfall: 125.5m);
        var form = new WaiveShortfallForm(Row(plan), Today, English) { Note = "Agreed" };

        await form.SendAsync(Client(sent), Cancellation);

        var call = sent.ShouldHaveSingleItem();
        call.Uri.ShouldBe(Base + "v1/plans/" + plan.Id.ToString("D") + "/waivers");
        call.Body!.ShouldContain("\"amount\":{\"amount\":\"125.50\",\"currency\":\"PLN\"}");
    }

    private static WaiveShortfallForm Form(decimal shortfall) => new(Row(Plan(shortfall: shortfall)), Today, English);
}
