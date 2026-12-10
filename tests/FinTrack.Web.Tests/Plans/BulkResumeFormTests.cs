using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Plans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>The "Resume all" form (plan 2 step 11, C12): what is offered, the last month per line, the request, the summary and the limits.</summary>
public class BulkResumeFormTests
{
    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static PlanRow Paused(YearMonth from, YearMonth? to, PauseMode mode = PauseMode.Shift) =>
        Row(Plan(Holiday, currentPause: Pause(from, to, mode)), Holiday);

    private static BulkResumeForm Form(IReadOnlyList<PlanRow> rows, Guid? scope = null) => BulkResumeForm.Create(rows, Today, English, scope);

    [Fact]
    public void Offered_AreThePausesCoveringTheCurrentMonthThatCanBeResumed_AllTicked()
    {
        var open = Paused(M(2026, 10), null);
        var bounded = Paused(M(2026, 11), M(2027, 1), PauseMode.Skip);
        var singleMonth = Paused(M(2026, 11), M(2026, 11));
        var noPause = Row(Plan(Car), Car);
        var future = Row(Plan(Holiday), Holiday);

        var form = Form([open, singleMonth, noPause, bounded, future]);

        form.Items.Select(item => item.Row).ShouldBe([open, bounded]);
        form.Items.ShouldAllBe(item => item.IsTicked);
        BulkResumeForm.AnyResumable([singleMonth, noPause, future], form.CurrentMonth).ShouldBeFalse();
        BulkResumeForm.AnyResumable([singleMonth, open], form.CurrentMonth).ShouldBeTrue();
    }

    [Fact]
    public void TheLastMonthOfEachLine_IsTheMonthBeforeTheFirstMonthToPayAgain()
    {
        var earlier = Paused(M(2026, 9), M(2027, 2));
        var startsNow = Paused(M(2026, 11), null);

        var form = Form([earlier, startsNow]);

        var first = form.Items[0];
        first.ResumeFrom.ShouldBe(M(2026, 11));
        first.LastPausedMonth.ShouldBe(M(2026, 10));
        var second = form.Items[1];
        second.ResumeFrom.ShouldBe(M(2026, 12));
        second.LastPausedMonth.ShouldBe(M(2026, 11));
    }

    [Fact]
    public void TheRequest_KeepsEachPausesFirstMonthAndMode_AndSetsItsLastMonth()
    {
        var shift = Paused(M(2026, 10), null, PauseMode.Shift);
        var skip = Paused(M(2026, 11), null, PauseMode.Skip);
        var form = Form([shift, skip]);

        var request = form.ToRequest();

        request.GroupId.ShouldBe(form.GroupId);
        request.OccurredOn.ShouldBe(Today);
        request.Note.ShouldBeNull();
        request.Lines.Count.ShouldBe(2);
        request.Lines[0].ShouldBe(new PlanPauseChangeLine(request.Lines[0].Id, shift.Plan.Id, shift.Plan.CurrentPause!.Id, M(2026, 10), PauseMode.Shift, M(2026, 10)));
        request.Lines[1].ShouldBe(new PlanPauseChangeLine(request.Lines[1].Id, skip.Plan.Id, skip.Plan.CurrentPause!.Id, M(2026, 11), PauseMode.Skip, M(2026, 11)));
        request.Lines.Select(line => line.Id).Distinct().Count().ShouldBe(2);
        request.Lines.ShouldAllBe(line => line.Id.Version == 7);
    }

    [Fact]
    public void TheIds_StayThroughUnticksScopeChangesAndRetries()
    {
        var first = Paused(M(2026, 10), null);
        var second = Row(Plan(Car, currentPause: Pause(M(2026, 10), null)), Car);
        var form = Form([first, second]);
        var before = form.ToRequest();

        form.SetTicked(first.Plan.Id, false);
        form.Scope = Car.Id;
        form.Scope = null;
        form.SetTicked(first.Plan.Id, true);
        var after = form.ToRequest();

        after.ShouldBe(before, new ChangesComparer());
        Form([first, second]).GroupId.ShouldNotBe(before.GroupId);
    }

    [Fact]
    public void TheScope_OffersOnlyOneBucketsPauses()
    {
        var holiday = Paused(M(2026, 10), null);
        var car = Row(Plan(Car, currentPause: Pause(M(2026, 10), null)), Car);

        var form = Form([holiday, car], Car.Id);

        form.Items.Select(item => item.Row).ShouldBe([car]);
        form.ToRequest().Lines.Single().PlanId.ShouldBe(car.Plan.Id);
    }

    [Fact]
    public void NoPlanTicked_IsPlansNone_AndTheRequestIsRefused()
    {
        var plan = Paused(M(2026, 10), null);
        var form = Form([plan]);
        form.SetTicked(plan.Plan.Id, false);

        form.Errors[PlanField.Plans].Code.ShouldBe("input.plans_none");
        form.IsValid.ShouldBeFalse();
        Should.Throw<InvalidOperationException>(() => form.ToRequest());
        Form([]).Errors[PlanField.Plans].Code.ShouldBe("input.plans_none");
    }

    [Fact]
    public void MoreThanFiftyPlans_IsPlansTooMany()
    {
        var rows = Enumerable.Range(0, 51).Select(_ => Paused(M(2026, 10), null)).ToList();
        var form = Form(rows);

        form.Errors[PlanField.Plans].Code.ShouldBe("input.plans_too_many");
        form.SetTicked(rows[0].Plan.Id, false);
        form.IsValid.ShouldBeTrue();
        form.ToRequest().Lines.Count.ShouldBe(ChangePlanPausesRequest.MaxLines);
    }

    [Theory]
    [InlineData(1, "Resume 1 plan")]
    [InlineData(3, "Resume 3 plans")]
    public void TheSummaryTitle_CountsThePlans(int count, string expected) =>
        Form([.. Enumerable.Range(0, count).Select(_ => Paused(M(2026, 10), null))]).SummaryTitle(L).ShouldBe(expected);

    [Fact]
    public void TheDetailLine_SaysThePauseNow_AndWhenThePlanPaysAgain_AndTheShortLineLeavesOutTheBucket()
    {
        var plan = Paused(M(2026, 10), M(2027, 1), PauseMode.Skip);
        var form = Form([plan]);

        form.DetailLine(form.Items.Single(), L).ShouldBe("Paused October 2026 to January 2027, the end stays. Pays again from November 2026.");
        plan.ShortLine(L, English).ShouldBe(plan.Describe(L, English).Substring("Holiday: ".Length));
        plan.ShortLine(L, English).ShouldNotContain("Holiday");
    }

    [Fact]
    public async Task ARefusal_IsMappedToItsPlan_AndTheFormKeepsItsIds()
    {
        var plan = Paused(M(2026, 10), null);
        var other = Paused(M(2026, 10), null);
        var form = Form([plan, other]);
        var before = form.ToRequest();
        var problem = "{\"status\":422,\"code\":\"plan.months_invalid\",\"params\":{\"planId\":\"" + other.Plan.Id + "\"}}";

        (await form.SubmitAsync(Client(sent, problem: problem), Cancellation)).ShouldBeFalse();

        form.Refusal!.PlanId.ShouldBe(other.Plan.Id);
        form.Refusal.Heading(form.Rows, L, English).ShouldBe("Nothing was written. Refused for " + other.Describe(L, English) + ".");
        form.ToRequest().ShouldBe(before, new ChangesComparer());
        sent.ShouldHaveSingleItem().Uri.ShouldBe(Base + "v1/plans/pauses/changes");

        form.SetTicked(other.Plan.Id, false);
        form.Refusal.ShouldBeNull();
    }

    [Fact]
    public async Task AnAcceptedSend_ClearsTheRefusal()
    {
        var form = Form([Paused(M(2026, 10), null)]);

        (await form.SubmitAsync(Client(sent), Cancellation)).ShouldBeTrue();

        form.Refusal.ShouldBeNull();
    }

    private sealed class ChangesComparer : IEqualityComparer<ChangePlanPausesRequest>
    {
        public bool Equals(ChangePlanPausesRequest? x, ChangePlanPausesRequest? y) =>
            x is not null && y is not null && x.GroupId == y.GroupId && x.OccurredOn == y.OccurredOn && x.Note == y.Note && x.Lines.SequenceEqual(y.Lines);

        public int GetHashCode(ChangePlanPausesRequest obj) => obj.GroupId.GetHashCode();
    }
}
