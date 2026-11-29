using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Plans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>The "Create a plan" dialog (plan 1b step 14): defaults from today, the server's rules checked before sending with its codes, and one ID per form.</summary>
public class CreatePlanFormTests
{
    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void ANewForm_StartsInTheCurrentMonth_WithNoEnd_AndNothingChosen()
    {
        var form = Form();

        form.From.ShouldBe(M(2026, 11));
        form.To.ShouldBeNull();
        form.Bucket.ShouldBeNull();
        form.AmountText.ShouldBeNull();
        form.Note.ShouldBeNull();
        form.Today.ShouldBe(Today);
    }

    [Fact]
    public void TheMonthDefault_FollowsToday_AtTheTurnOfAYear() =>
        new CreatePlanForm(new DateOnly(2027, 1, 1), English).From.ShouldBe(M(2027, 1));

    [Fact]
    public void OnlyActiveBucketsOfTheOwner_AreOffered()
    {
        var archived = Bucket("Old", Currency.Pln) with { Status = BucketStatus.Archived };
        var system = Bucket(null, Currency.Pln) with { SystemRole = BucketSystemRole.Unallocated };

        CreatePlanForm.Offered([Holiday, archived, system, Car]).ShouldBe([Holiday, Car]);
    }

    [Fact]
    public void AValidForm_BuildsTheRequest_WithEveryField()
    {
        var form = Form();
        form.Bucket = Holiday;
        form.AmountText = "500";
        form.From = M(2026, 9);
        form.To = M(2027, 3);
        form.Note = "Summer";

        var request = form.ToRequest();

        request.Id.ShouldBe(form.Id);
        request.BucketId.ShouldBe(Holiday.Id);
        request.Amount.ShouldBe(Money.From(500m, Currency.Pln));
        request.ValidFrom.ShouldBe(M(2026, 9));
        request.ValidTo.ShouldBe(M(2027, 3));
        request.OccurredOn.ShouldBe(Today);
        request.Note.ShouldBe("Summer");
        request.Tags.ShouldBeNull();
        form.IsValid.ShouldBeTrue();
        form.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void ThePlansDateIsToday_AndTheAmountIsInTheBucketsCurrency()
    {
        var form = Form();
        form.Bucket = Car;
        form.AmountText = "12.50";

        var request = form.ToRequest();

        request.OccurredOn.ShouldBe(Today);
        request.Amount.ShouldBe(Money.From(12.5m, Currency.Eur));
    }

    [Fact]
    public void TheId_IsAVersion7Guid_FixedForTheLifeOfTheForm_AndNewForANewForm()
    {
        var form = Valid();

        var first = form.ToRequest().Id;
        form.AmountText = "600";
        var second = form.ToRequest().Id;

        first.ShouldBe(second);
        first.ShouldBe(form.Id);
        first.Version.ShouldBe(7);
        Valid().Id.ShouldNotBe(first);
    }

    [Fact]
    public void WithoutABucket_TheTargetIsRequired_AndTheAmountIsNotJudged()
    {
        var form = Form();
        form.AmountText = "abc";

        form.Errors.Keys.ShouldBe([PlanField.Bucket]);
        form.Errors[PlanField.Bucket].Code.ShouldBe("input.target_required");
        form.IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, "input.amount_required")]
    [InlineData("", "input.amount_required")]
    [InlineData("abc", "input.amount_invalid")]
    [InlineData("12,50", "input.amount_invalid")]
    [InlineData("0", "money.amount_not_positive")]
    [InlineData("-5", "money.amount_not_positive")]
    [InlineData("1.234", "money.too_many_decimals")]
    public void TheAmount_IsReadStrictly_AndMustBeAboveZero(string? text, string code)
    {
        var form = Valid();
        form.AmountText = text;

        form.Errors.Keys.ShouldBe([PlanField.Amount]);
        form.Errors[PlanField.Amount].Code.ShouldBe(code);
    }

    [Fact]
    public void AnEndBeforeTheStart_IsMonthsInvalid_AndTheSameMonthIsFine()
    {
        var form = Valid();
        form.From = M(2026, 11);
        form.To = M(2026, 10);

        form.Errors[PlanField.To].Code.ShouldBe("plan.months_invalid");

        form.To = M(2026, 11);
        form.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void ANoteTheServerWouldRefuse_IsRefusedHere_AndAnEmptyOneIsNoNote()
    {
        var form = Valid();
        form.Note = " padded ";
        form.Errors[PlanField.Note].Code.ShouldBe("input.note_invalid");

        form.Note = string.Empty;
        form.ToRequest().Note.ShouldBeNull();
    }

    [Fact]
    public void EveryErrorIsReported_NotOnlyTheFirst()
    {
        var form = Form();
        form.To = M(2026, 1);
        form.Note = " x";

        form.Errors.Keys.ShouldBe([PlanField.Bucket, PlanField.To, PlanField.Note], ignoreOrder: true);
    }

    [Fact]
    public void ToRequest_OfAnInvalidForm_IsABug() =>
        Should.Throw<InvalidOperationException>(() => Form().ToRequest());

    [Fact]
    public void TheSummary_NamesTheBucketTheAmountAndTheMonths()
    {
        var form = Valid();
        form.To = M(2027, 3);
        form.Note = "Summer";

        form.Summary(L).Select(line => (line.LabelKey, line.Value)).ShouldBe(
        [
            ("Plans.Summary.Bucket", "Holiday"),
            ("Plans.Summary.Amount", "PLN\u00A0500.00"),
            ("Plans.Summary.From", "November 2026"),
            ("Plans.Summary.To", "March 2027"),
            ("Plans.Summary.Note", "Summer"),
        ]);
    }

    [Fact]
    public void TheSummary_SaysNoEnd_AndLeavesOutAMissingNote()
    {
        var lines = Valid().Summary(L);

        lines.Single(line => line.LabelKey == "Plans.Summary.To").Value.ShouldBe("No end");
        lines.ShouldNotContain(line => line.LabelKey == "Plans.Summary.Note");
    }

    [Fact]
    public async Task Send_CreatesThePlan_AtThePlansRoute_WithTheFormsId()
    {
        var form = Valid();

        var result = await form.SendAsync(Client(sent), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        var call = sent.ShouldHaveSingleItem();
        call.Method.ShouldBe(HttpMethod.Post);
        call.Uri.ShouldBe(Base + "v1/plans");
        call.Body!.ShouldContain("\"id\":\"" + form.Id.ToString("D") + "\"");
    }

    private static CreatePlanForm Form() => new(Today, English);

    private static CreatePlanForm Valid()
    {
        var form = Form();
        form.Bucket = Holiday;
        form.AmountText = "500";
        return form;
    }
}
