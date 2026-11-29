using System.Globalization;
using System.Net;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Api;
using FinTrack.Web.Buckets;
using FinTrack.Web.Formatting;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Buckets;

/// <summary>
/// The "Set limit" dialog's form (plan 1b step 15, B12): prefilled with the limit in force, one form to set, change and remove, the
/// same limit refused before sending, and the exact request including a removal.
/// </summary>
public class BucketLimitFormTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void WithoutALimit_TheAmountIsEmpty_AndNoRemovalIsOffered()
    {
        var form = Form(limit: null);

        form.LimitText.ShouldBeNull();
        form.CurrentLimit.ShouldBeNull();
        form.CanRemove.ShouldBeFalse();
    }

    [Fact]
    public void WithALimit_TheAmountIsPrefilledInTheOwnersFormat_AndRemovalIsOffered()
    {
        var form = Form(limit: 5000m, culture: Polish);

        form.LimitText.ShouldBe(MoneyInput.Edit(Money.From(5000m, Currency.Pln), Polish));
        form.LimitText.ShouldBe("5000,00");
        form.CanRemove.ShouldBeTrue();
        form.Check().Errors.ShouldContainKey(BucketLimitForm.LimitField);
    }

    [Fact]
    public void ANewLimit_BecomesItsRequest_WithTodayAndTheFormsId()
    {
        var form = Form(limit: null);
        form.LimitText = "5000.50";
        form.Note = "Holiday fund";

        var request = form.ToRequest();

        request.ShouldBe(new SetBucketLimitRequest(form.Id, Today, Money.From(5000.50m, Currency.Pln), "Holiday fund"));
        request.Tags.ShouldBeNull();
        form.ToRequest().Id.ShouldBe(form.Id);
    }

    [Fact]
    public void AChangedLimit_IsSent_AndTheSameLimitIsRefusedBeforeSending()
    {
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        form.ToRequest().Limit.ShouldBe(Money.From(6000m, Currency.Pln));

        form.LimitText = "5000";
        form.Errors[BucketLimitForm.LimitField].Code.ShouldBe("input.limit_unchanged");
        form.Check().Request.ShouldBeNull();

        form.LimitText = "5000.01";
        form.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Removing_SendsNoLimit_AndRemovingAnAbsentOneIsRefused()
    {
        var form = Form(limit: 5000m);
        form.NoLimit = true;

        form.ToRequest().ShouldBe(new SetBucketLimitRequest(form.Id, Today, null, null));

        var none = Form(limit: null);
        none.NoLimit = true;
        none.Errors[BucketLimitForm.LimitField].Code.ShouldBe("input.limit_unchanged");
    }

    [Theory]
    [InlineData(null, "input.amount_required")]
    [InlineData("", "input.amount_required")]
    [InlineData("abc", "input.amount_invalid")]
    [InlineData("0", "money.amount_not_positive")]
    [InlineData("-5", "money.amount_not_positive")]
    [InlineData("10.005", "money.too_many_decimals")]
    public void ABadAmount_IsRefusedWithTheServersCodeOrAnInputCode(string? text, string code)
    {
        var form = Form(limit: null, culture: English);
        form.LimitText = text;

        form.Errors[BucketLimitForm.LimitField].Code.ShouldBe(code);
    }

    [Fact]
    public void ANoteTheServerWouldRefuse_IsRefused()
    {
        var form = Form(limit: null);
        form.LimitText = "100";
        form.Note = " padded";

        form.Errors[BucketLimitForm.NoteField].Code.ShouldBe("input.note_invalid");
    }

    [Fact]
    public void TheIdIsMadeOnce_AndEverySubmitSendsIt()
    {
        var form = Form(limit: null);
        form.LimitText = "100";

        var ids = Enumerable.Range(0, 3).Select(_ => form.ToRequest().Id).Distinct().ToList();

        ids.ShouldBe([form.Id]);
        form.Id.Version.ShouldBe(7);
        Form(limit: null).Id.ShouldNotBe(form.Id);
    }

    [Fact]
    public void TheSummary_NamesTheBucket_TheLimitNow_TheNewLimit_AndTheDay()
    {
        var form = Form(limit: 5000m);
        form.LimitText = "6000";

        var lines = form.Summary(L);

        lines.Select(line => line.LabelKey).ShouldBe(["Buckets.Limit.Summary.Bucket", "Buckets.Limit.Summary.Current", "Buckets.Limit.Summary.New", "Buckets.Limit.Summary.From"]);
        lines[0].Value.ShouldBe("Holiday");
        lines[1].Value.ShouldBe(MoneyFormatter.Format(Money.From(5000m, Currency.Pln), English));
        lines[2].Value.ShouldBe(MoneyFormatter.Format(Money.From(6000m, Currency.Pln), English));
        lines[3].Value.ShouldBe(Today.ToString("d", English));
        lines.ShouldAllBe(line => !L[line.LabelKey].ResourceNotFound);
    }

    [Fact]
    public void TheSummary_SaysNoLimit_ForARemovalAndForAnAbsentLimit_AndAddsTheNote()
    {
        var removal = Form(limit: 5000m);
        removal.NoLimit = true;
        removal.Summary(L)[2].Value.ShouldBe("No limit");

        var first = Form(limit: null);
        first.LimitText = "100";
        first.Note = "Cap";
        var lines = first.Summary(L);
        lines[1].Value.ShouldBe("No limit");
        lines[^1].ShouldBe(new FinTrack.Web.Plans.SummaryLine("Buckets.Limit.Summary.Note", "Cap"));
    }

    [Theory]
    [InlineData("1000", true)]
    [InlineData("1200", true)]
    [InlineData("1200.01", false)]
    [InlineData("3000", false)]
    public void TheSummaryWarns_OnlyWhenTheNewLimitIsAtOrBelowWhatTheBucketHolds(string text, bool warns)
    {
        var form = Form(limit: 5000m, netContributed: 1200m);
        form.LimitText = text;

        var note = form.SummaryNote(L);

        (note is not null).ShouldBe(warns);
        if (warns)
        {
            note!.ShouldContain(MoneyFormatter.Format(Money.From(1200m, Currency.Pln), English));
        }
    }

    [Fact]
    public void ARemoval_NeverWarns()
    {
        var form = Form(limit: 5000m, netContributed: 6000m);
        form.NoLimit = true;

        form.SummaryNote(L).ShouldBeNull();
    }

    [Fact]
    public async Task Send_PostsToTheBucketsLimitRoute_WithTheRequestBody()
    {
        var sent = new List<(HttpMethod Method, string Uri, string? Body)>();
        var form = Form(limit: null);
        form.LimitText = "5000";

        var result = await form.SendAsync(new BucketsClient(new ApiClient(new HttpClient(new Recorder(sent)) { BaseAddress = new Uri(Base) })), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/buckets/" + Holiday.Id.ToString("D") + "/limit",
            "{\"id\":\"" + form.Id.ToString("D") + "\",\"occurredOn\":\"2026-11-29\",\"limit\":{\"amount\":\"5000.00\",\"currency\":\"PLN\"},\"note\":null,\"tags\":null}"));
    }

    private static BucketLimitForm Form(decimal? limit, decimal netContributed = 0m, CultureInfo? culture = null)
    {
        var bucket = Holiday;
        var summary = new BucketSummaryDto(bucket.Id, bucket.Name, bucket.Currency, bucket.Kind, null, bucket.SystemRole,
            Money.From(netContributed, Currency.Pln), Money.From(netContributed, Currency.Pln), Money.Zero(Currency.Pln), 0,
            limit is { } value ? Money.From(value, Currency.Pln) : null, limit is { } cap && netContributed >= cap)
        {
            DueByPlans = Money.Zero(Currency.Pln),
            Shortfall = Money.Zero(Currency.Pln),
        };

        return new BucketLimitForm(bucket, summary, Today, culture ?? English);
    }

    private sealed class Recorder(List<(HttpMethod, string, string?)> sent) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            sent.Add((request.Method, request.RequestUri!.ToString(), request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
