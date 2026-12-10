using System.Net;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Web.Plans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>The "Pause plans" form (plan 2 step 11, C12): who is offered, ticks, months, limits, IDs, the request, the summary and a refusal.</summary>
public class BulkPauseFormTests
{
    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static BulkPauseCandidate Candidate(PlanDto plan, BucketDto? bucket, params PlanPauseDto[] pauses) =>
        new(new PlanRow(plan, bucket), pauses);

    private static BulkPauseForm Form(IReadOnlyList<BulkPauseCandidate> candidates, Guid? scope = null) =>
        BulkPauseForm.Create(candidates, Today, English, scope);

    [Fact]
    public void ANewForm_StartsInTheCurrentMonth_UntilChanged_InShiftMode_WithEveryEligiblePlanTicked()
    {
        var first = Candidate(Plan(Holiday), Holiday);
        var second = Candidate(Plan(Car), Car);

        var form = Form([first, second]);

        form.From.ShouldBe(M(2026, 11));
        form.To.ShouldBeNull();
        form.Mode.ShouldBe(PauseMode.Shift);
        form.Today.ShouldBe(Today);
        form.Items.ShouldAllBe(item => item.IsEligible && item.IsTicked);
        form.Ticked.Select(item => item.Row.Plan.Id).ShouldBe([first.Row.Plan.Id, second.Row.Plan.Id]);
        form.GroupId.Version.ShouldBe(7);
    }

    [Fact]
    public void APlanWhoseBucketIsUnknown_IsListedUnticked_WithItsReason()
    {
        var form = Form([Candidate(Plan(Holiday), bucket: null)]);

        var item = form.Items.ShouldHaveSingleItem();
        item.Reason.ShouldBe(PauseIneligibility.BucketUnknown);
        item.IsTicked.ShouldBeFalse();
        item.NotPausedReason(L).ShouldBe("its bucket is not in your list");
    }

    [Fact]
    public void APlanInAnArchivedBucket_IsListedUnticked_WithItsReason()
    {
        var archived = Holiday with { Status = BucketStatus.Archived };

        var item = Form([Candidate(Plan(archived), archived)]).Items.ShouldHaveSingleItem();

        item.Reason.ShouldBe(PauseIneligibility.BucketArchived);
        item.IsTicked.ShouldBeFalse();
        item.NotPausedReason(L).ShouldBe("its bucket is archived");
    }

    [Fact]
    public void AnEndedPlan_IsListedUnticked_WithItsReason()
    {
        var item = Form([Candidate(Plan(Holiday, status: PlanStatus.Ended, shortfall: 100m), Holiday)]).Items.ShouldHaveSingleItem();

        item.Reason.ShouldBe(PauseIneligibility.Ended);
        item.IsTicked.ShouldBeFalse();
        item.NotPausedReason(L).ShouldBe("the plan has ended");
    }

    [Fact]
    public void APlanWithAPauseInTheChosenMonths_IsListedUnticked_WithItsReason()
    {
        var form = Form([Candidate(Plan(Holiday), Holiday, Pause(M(2026, 11), M(2026, 12)))]);

        var item = form.Items.ShouldHaveSingleItem();
        item.Reason.ShouldBe(PauseIneligibility.Overlaps);
        item.IsTicked.ShouldBeFalse();
        item.NotPausedReason(L).ShouldBe("it is already paused in some of these months");
    }

    [Fact]
    public void WhenSeveralReasonsApply_TheBucketComesBeforeTheEndAndTheEndBeforeTheOverlap()
    {
        var archived = Holiday with { Status = BucketStatus.Archived };
        var plan = Plan(archived, status: PlanStatus.Ended, shortfall: 10m);

        Form([Candidate(plan, archived, Pause(M(2026, 11), null))]).Items.Single().Reason.ShouldBe(PauseIneligibility.BucketArchived);
        Form([Candidate(Plan(Holiday, status: PlanStatus.Ended, shortfall: 10m), Holiday, Pause(M(2026, 11), null))]).Items.Single().Reason.ShouldBe(PauseIneligibility.Ended);
    }

    [Fact]
    public void ChangingTheMonths_ChecksEveryPlanAgain()
    {
        var plan = Candidate(Plan(Holiday), Holiday, Pause(M(2027, 1), M(2027, 2)));
        var form = Form([plan]);
        form.To = M(2026, 12);
        form.Items.Single().IsEligible.ShouldBeTrue();

        form.To = M(2027, 1);
        form.Items.Single().Reason.ShouldBe(PauseIneligibility.Overlaps);
        form.Ticked.ShouldBeEmpty();

        form.To = M(2026, 12);
        form.Items.Single().IsEligible.ShouldBeTrue();
        form.Ticked.ShouldHaveSingleItem();

        form.To = null;
        form.Items.Single().Reason.ShouldBe(PauseIneligibility.Overlaps);

        form.From = M(2027, 3);
        form.Items.Single().IsEligible.ShouldBeTrue();
    }

    [Fact]
    public void APlanTheOwnerUnticked_StaysUnticked_WhenTheMonthsChange_AndAPlanThatBecomesEligibleIsTickedAgain()
    {
        var kept = Candidate(Plan(Holiday), Holiday);
        var toggled = Candidate(Plan(Car), Car, Pause(M(2027, 1), M(2027, 1)));
        var form = Form([kept, toggled]);
        form.To = M(2026, 12);

        form.SetTicked(kept.Row.Plan.Id, false);
        form.To = M(2027, 1);
        form.Ticked.ShouldBeEmpty();

        form.To = M(2026, 12);
        form.Ticked.Select(item => item.Row.Plan.Id).ShouldBe([toggled.Row.Plan.Id]);

        form.SetTicked(kept.Row.Plan.Id, true);
        form.Ticked.Count.ShouldBe(2);
    }

    [Fact]
    public void AnIneligiblePlan_CannotBeTicked()
    {
        var plan = Candidate(Plan(Holiday, status: PlanStatus.Ended, shortfall: 10m), Holiday);
        var form = Form([plan]);

        form.SetTicked(plan.Row.Plan.Id, true);

        form.Ticked.ShouldBeEmpty();
    }

    [Fact]
    public void LastMonthBeforeTheFirst_IsMonthsInvalid_AndNoPlanIsJudgedByItsPauses()
    {
        var form = Form([Candidate(Plan(Holiday), Holiday, Pause(M(2026, 12), M(2026, 12)))]);
        form.From = M(2026, 12);
        form.To = M(2026, 11);

        form.Errors[PlanField.To].Code.ShouldBe("plan.months_invalid");
        form.IsValid.ShouldBeFalse();
        form.Items.Single().IsEligible.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => form.ToRequest());
    }

    [Fact]
    public void NoPlanTicked_IsPlansNone()
    {
        var plan = Candidate(Plan(Holiday), Holiday);
        var form = Form([plan]);
        form.SetTicked(plan.Row.Plan.Id, false);

        form.Errors[PlanField.Plans].Code.ShouldBe("input.plans_none");
        form.IsValid.ShouldBeFalse();
        Form([]).Errors[PlanField.Plans].Code.ShouldBe("input.plans_none");
    }

    [Fact]
    public void MoreThanFiftyPlansTicked_IsPlansTooMany_AndFiftyIsFine()
    {
        var plans = Enumerable.Range(0, 51).Select(_ => Candidate(Plan(Holiday), Holiday)).ToList();
        var form = Form(plans);

        form.Errors[PlanField.Plans].Code.ShouldBe("input.plans_too_many");
        form.Errors[PlanField.Plans].Parameters["max"].ShouldBe("50");

        form.SetTicked(plans[0].Row.Plan.Id, false);

        form.IsValid.ShouldBeTrue();
        form.ToRequest().Lines.Count.ShouldBe(PausePlansRequest.MaxLines);
    }

    [Fact]
    public void ANoteTheServerWouldRefuse_IsAnError()
    {
        var form = Form([Candidate(Plan(Holiday), Holiday)]);
        form.Note = new string('x', 5000);

        form.Errors.Keys.ShouldBe([PlanField.Note]);
    }

    [Fact]
    public void TheGroupAndThePauseIds_StayThroughEdits_ScopeChangesAndRetries()
    {
        var first = Candidate(Plan(Holiday), Holiday);
        var second = Candidate(Plan(Car), Car);
        var form = Form([first, second]);
        var before = form.ToRequest();

        form.From = M(2026, 12);
        form.Mode = PauseMode.Skip;
        form.Note = "Trip";
        form.Scope = Car.Id;
        form.Scope = null;
        form.SetCandidates([second, first]);
        var after = form.ToRequest();

        after.GroupId.ShouldBe(before.GroupId);
        after.Lines.Select(line => line.PauseId).ShouldBe(before.Lines.Select(line => line.PauseId).Reverse());
        after.Lines.Select(line => line.PauseId).Distinct().Count().ShouldBe(2);
        before.Lines.Select(line => line.PauseId).ShouldAllBe(id => id.Version == 7);
        Form([first, second]).GroupId.ShouldNotBe(before.GroupId);
    }

    [Fact]
    public void TheRequest_HasTheTickedPlans_TheMonthsTheModeTodayAndTheNote()
    {
        var first = Candidate(Plan(Holiday), Holiday);
        var second = Candidate(Plan(Car), Car);
        var third = Candidate(Plan(Holiday), Holiday);
        var form = Form([first, second, third]);
        form.From = M(2026, 12);
        form.To = M(2027, 1);
        form.Mode = PauseMode.Skip;
        form.Note = "Quiet";
        form.SetTicked(second.Row.Plan.Id, false);

        var request = form.ToRequest();

        request.GroupId.ShouldBe(form.GroupId);
        request.From.ShouldBe(M(2026, 12));
        request.To.ShouldBe(M(2027, 1));
        request.Mode.ShouldBe(PauseMode.Skip);
        request.OccurredOn.ShouldBe(Today);
        request.Note.ShouldBe("Quiet");
        request.Tags.ShouldBeNull();
        request.Lines.Select(line => line.PlanId).ShouldBe([first.Row.Plan.Id, third.Row.Plan.Id]);
    }

    [Fact]
    public void AnOpenPauseWithoutANote_SendsNoLastMonthAndNoNote()
    {
        var request = Form([Candidate(Plan(Holiday), Holiday)]).ToRequest();

        request.To.ShouldBeNull();
        request.Note.ShouldBeNull();
    }

    [Fact]
    public void TheScope_ListsOnlyOneBucketsPlans_AndTheOthersAreNotSent()
    {
        var holiday = Candidate(Plan(Holiday), Holiday);
        var car = Candidate(Plan(Car), Car);
        var form = Form([holiday, car], Car.Id);

        form.Items.Select(item => item.Row.Plan.Id).ShouldBe([car.Row.Plan.Id]);
        form.ToRequest().Lines.Single().PlanId.ShouldBe(car.Row.Plan.Id);

        form.Scope = null;
        form.Items.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(1, "Pause 1 plan")]
    [InlineData(2, "Pause 2 plans")]
    public void TheSummaryTitle_CountsThePlans(int count, string expected)
    {
        var form = Form([.. Enumerable.Range(0, count).Select(_ => Candidate(Plan(Holiday), Holiday))]);

        form.SummaryTitle(L).ShouldBe(expected);
    }

    [Fact]
    public void TheSummary_SaysTheMonths_TheModesEffect_TheDateAndTheNote_AndNoNewEndIsComputed()
    {
        var form = Form([Candidate(Plan(Holiday), Holiday)]);
        form.From = M(2026, 12);
        form.To = M(2027, 1);
        form.Mode = PauseMode.Shift;
        form.Note = "Trip";

        var lines = form.Summary(L);

        lines.Select(line => line.LabelKey).ShouldBe(["Plans.Summary.PauseFrom", "Plans.Summary.PauseTo", "Plans.Summary.PauseMode", "Plans.Bulk.Summary.Date", "Plans.Summary.Note"]);
        lines[0].Value.ShouldBe("December 2026");
        lines[1].Value.ShouldBe("January 2027");
        lines[2].Value.ShouldBe("Shift: each plan's last month moves later by the paused months.");
        lines[3].Value.ShouldBe(Today.ToString("d", English));
        lines[4].Value.ShouldBe("Trip");

        form.Mode = PauseMode.Skip;
        form.To = null;
        form.Note = null;
        var skipped = form.Summary(L);
        skipped.Count.ShouldBe(4);
        skipped[1].Value.ShouldBe("Until changed");
        skipped[2].Value.ShouldBe("Skip: the paused months are dropped, each plan's last month stays.");
    }

    [Fact]
    public void TheNotPausedLines_NameEveryPlanLeftOut_WithItsReason()
    {
        var ended = Candidate(Plan(Holiday, status: PlanStatus.Ended, shortfall: 10m), Holiday);
        var left = Candidate(Plan(Car), Car);
        var ticked = Candidate(Plan(Holiday), Holiday);
        var form = Form([ended, left, ticked]);
        form.SetTicked(left.Row.Plan.Id, false);

        form.NotPausedLines(L).ShouldBe(
        [
            "Not paused: " + ended.Row.Describe(L, English) + " (the plan has ended)",
            "Not paused: " + left.Row.Describe(L, English) + " (left unticked)",
        ]);
    }

    [Fact]
    public async Task ARefusalNamingAPlan_IsMappedToItsLine_AndTheFormStaysWithTheSameIds()
    {
        var car = Candidate(Plan(Car), Car);
        var holiday = Candidate(Plan(Holiday), Holiday);
        var form = Form([car, holiday]);
        var before = form.ToRequest();
        var problem = "{\"type\":\"urn:fintrack:error:plan.past_period_changed\",\"title\":\"plan.past_period_changed\",\"status\":422,\"code\":\"plan.past_period_changed\","
            + "\"params\":{\"month\":\"2026-10\",\"planId\":\"" + car.Row.Plan.Id + "\"},\"errors\":[]}";

        var accepted = await form.SubmitAsync(Client(sent, problem: problem), Cancellation);

        accepted.ShouldBeFalse();
        var refusal = form.Refusal.ShouldNotBeNull();
        refusal.PlanId.ShouldBe(car.Row.Plan.Id);
        refusal.IsTransportFailure.ShouldBeFalse();
        refusal.Heading([car.Row, holiday.Row], L, English).ShouldBe("Nothing was written. Refused for " + car.Row.Describe(L, English) + ".");
        refusal.Text(L, English).ShouldContain("October 2026");
        form.Ticked.Count.ShouldBe(2);
        form.ToRequest().ShouldBe(before, new RequestComparer());

        // Anything the owner changes clears the marker; a send again carries the same IDs.
        form.SetTicked(car.Row.Plan.Id, false);
        form.Refusal.ShouldBeNull();
    }

    [Fact]
    public async Task ARefusalWithoutAPlan_SaysNothingWasWritten_AndAnUnknownPlanIsNamedSo()
    {
        var form = Form([Candidate(Plan(Holiday), Holiday)]);

        await form.SubmitAsync(Client(sent, problem: "{\"status\":422,\"code\":\"entry.date_in_future\",\"params\":{}}"), Cancellation);
        form.Refusal!.PlanId.ShouldBeNull();
        form.Refusal.Heading([], L, English).ShouldBe("Nothing was written.");

        var stranger = Guid.CreateVersion7();
        await form.SubmitAsync(Client(sent, problem: "{\"status\":404,\"code\":\"plan.not_found\",\"params\":{\"planId\":\"" + stranger + "\"}}", status: HttpStatusCode.NotFound), Cancellation);
        form.Refusal!.Heading([], L, English).ShouldBe("Nothing was written. Refused for Unknown plan.");
    }

    [Fact]
    public async Task AFailureOfTheConnection_IsNotSaidToHaveWrittenNothing()
    {
        var form = Form([Candidate(Plan(Holiday), Holiday)]);

        await form.SubmitAsync(Client(sent, problem: "{\"status\":500,\"code\":\"server.error\",\"params\":{}}", status: HttpStatusCode.InternalServerError), Cancellation);

        form.Refusal!.IsTransportFailure.ShouldBeTrue();
        form.Refusal.Heading([], L, English).ShouldBeNull();
    }

    [Fact]
    public async Task AnAcceptedSend_PostsTheRequestOnce_AndClearsTheRefusal()
    {
        var form = Form([Candidate(Plan(Holiday), Holiday)]);

        (await form.SubmitAsync(Client(sent), Cancellation)).ShouldBeTrue();

        form.Refusal.ShouldBeNull();
        var call = sent.ShouldHaveSingleItem();
        call.Uri.ShouldBe(Base + "v1/plans/pauses");
        call.Body!.ShouldContain(form.GroupId.ToString());
    }

    [Fact]
    public void EveryReason_HasACapitalisedCaption_AndALowercasePhraseForTheSummary()
    {
        var archived = Holiday with { Status = BucketStatus.Archived };
        var items = new[]
        {
            Form([Candidate(Plan(Holiday), bucket: null)]).Items.Single(),
            Form([Candidate(Plan(archived), archived)]).Items.Single(),
            Form([Candidate(Plan(Holiday, status: PlanStatus.Ended, shortfall: 1m), Holiday)]).Items.Single(),
            Form([Candidate(Plan(Holiday), Holiday, Pause(M(2026, 11), null))]).Items.Single(),
        };

        foreach (var item in items)
        {
            item.NotPausedCaption(L).ShouldStartWith(char.ToUpper(item.NotPausedReason(L)[0]).ToString());
            item.NotPausedCaption(L).ShouldEndWith(".");
            L["Plans.Bulk.Reason." + item.Reason + ".Caption"].ResourceNotFound.ShouldBeFalse();
        }

        var unticked = Form([Candidate(Plan(Holiday), Holiday)]);
        unticked.SetTicked(unticked.Items.Single().Row.Plan.Id, false);
        unticked.Items.Single().NotPausedCaption(L).ShouldBe("Left unticked.");
    }

    [Fact]
    public void PausePlans_IsOfferedOnlyWhileSomeListedPlanHasNotEnded()
    {
        var ended = Row(Plan(Holiday, status: PlanStatus.Ended, shortfall: 1m), Holiday);
        var active = Row(Plan(Holiday), Holiday);

        BulkPauseForm.AnyPausable([ended]).ShouldBeFalse();
        BulkPauseForm.AnyPausable([]).ShouldBeFalse();
        BulkPauseForm.AnyPausable([ended, active]).ShouldBeTrue();
    }

    [Fact]
    public async Task ConfirmStaysOn_AfterAConcurrencyConflict_WithTheSameIds_AndOffAfterAnOverlap()
    {
        var form = Form([Candidate(Plan(Holiday), Holiday)]);
        var before = form.ToRequest();

        await form.SubmitAsync(Client(sent, problem: "{\"status\":409,\"code\":\"concurrency.conflict\",\"params\":{}}", status: HttpStatusCode.Conflict), Cancellation);
        form.CanConfirm.ShouldBeTrue();
        form.ToRequest().Lines.ShouldBe(before.Lines);
        form.ToRequest().GroupId.ShouldBe(before.GroupId);

        await form.SubmitAsync(Client(sent, problem: "{\"status\":422,\"code\":\"plan.pause_overlaps\",\"params\":{}}"), Cancellation);
        form.CanConfirm.ShouldBeFalse();
    }

    [Fact]
    public void EveryTextTheFormUses_IsInTheResources()
    {
        string[] keys =
        [
            "Plans.Bulk.Pause", "Plans.Bulk.ResumeAll", "Plans.Bulk.Pause.PageTitle", "Plans.Bulk.Pause.Description", "Plans.Bulk.Resume.PageTitle",
            "Plans.Bulk.Resume.Description", "Plans.Bulk.Scope", "Plans.Bulk.Scope.All", "Plans.Bulk.PlansPause", "Plans.Bulk.PlansResume", "Plans.Bulk.Field.Date",
            "Plans.Bulk.Summary.Date", "Plans.Bulk.Summary.Plans", "Plans.Bulk.Summary.Title.One", "Plans.Bulk.Summary.Title.Other",
            "Plans.Bulk.Resume.Summary.Title.One", "Plans.Bulk.Resume.Summary.Title.Other", "Plans.Bulk.Summary.NotPaused", "Plans.Bulk.Resume.Detail", "Plans.Bulk.PlanLine",
            "Plans.Bulk.Mode.Shift", "Plans.Bulk.Mode.Skip", "Plans.Bulk.Reason.BucketUnknown", "Plans.Bulk.Reason.BucketArchived", "Plans.Bulk.Reason.Ended",
            "Plans.Bulk.Reason.Overlaps", "Plans.Bulk.Reason.Unticked", "Plans.Bulk.RefusedFor", "Plans.Bulk.NothingWritten", "Plans.Bulk.UnknownPlan",
            "Plans.Bulk.Refused", "Plans.Bulk.Confirm.Pause", "Plans.Bulk.Confirm.Resume", "Plans.Bulk.Done.Paused", "Plans.Bulk.Done.Resumed",
            "Plans.Bulk.Pause.Empty.Title", "Plans.Bulk.Pause.Empty.Text", "Plans.Bulk.Resume.Empty.Title", "Plans.Bulk.Resume.Empty.Text",
        ];

        keys.Where(key => L[key].ResourceNotFound).ShouldBeEmpty();
    }

    private sealed class RequestComparer : IEqualityComparer<PausePlansRequest>
    {
        public bool Equals(PausePlansRequest? x, PausePlansRequest? y) =>
            x is not null && y is not null && x.GroupId == y.GroupId && x.From == y.From && x.To == y.To && x.Mode == y.Mode && x.OccurredOn == y.OccurredOn
            && x.Note == y.Note && x.Lines.SequenceEqual(y.Lines);

        public int GetHashCode(PausePlansRequest obj) => obj.GroupId.GetHashCode();
    }
}
