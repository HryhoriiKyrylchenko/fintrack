using System.Globalization;
using System.Net;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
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

        request.Goal.ShouldBeNull();
        request.Limit.ShouldBe(new SetBucketLimitRequest(form.Id, Today, Money.From(5000.50m, Currency.Pln), "Holiday fund"));
        request.Limit!.Tags.ShouldBeNull();
        form.ToRequest().Limit!.Id.ShouldBe(form.Id);
    }

    [Fact]
    public void AChangedLimit_IsSent_AndTheSameLimitIsRefusedBeforeSending()
    {
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        form.ToRequest().Limit!.Limit.ShouldBe(Money.From(6000m, Currency.Pln));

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

        form.ToRequest().ShouldBe(new BucketLimitChanges(new SetBucketLimitRequest(form.Id, Today, null, null), null));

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

        var ids = Enumerable.Range(0, 3).Select(_ => form.ToRequest().Limit!.Id).Distinct().ToList();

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

    [Fact]
    public void TheGoalDate_IsPrefilledFromTheBucket_AndDefaultsToTheOwnersCurrentMonth()
    {
        var without = Form(limit: 5000m);
        without.GoalMonth.ShouldBeNull();
        without.CurrentMonth.ShouldBe(M(2026, 11));
        without.DefaultGoalMonth.ShouldBe(M(2026, 11));

        var with = Form(limit: 5000m, goal: M(2027, 6));
        with.GoalMonth.ShouldBe(M(2027, 6));
        with.DefaultGoalMonth.ShouldBe(M(2027, 6));
    }

    [Fact]
    public async Task OnlyTheLimitChanged_SendsOnlyTheLimit()
    {
        var api = new FakeApi();
        var form = Form(limit: 5000m, goal: M(2027, 6));
        form.LimitText = "6000";

        (await form.SendAsync(api.Client, Cancellation)).IsSuccess.ShouldBeTrue();

        api.Sent.ShouldHaveSingleItem().Uri.ShouldEndWith("/limit");
    }

    [Fact]
    public async Task OnlyTheGoalChanged_SendsOnlyTheGoal_AndTheSummaryNamesOnlyTheGoal()
    {
        var api = new FakeApi();
        var form = Form(limit: 5000m);
        form.GoalMonth = M(2027, 6);

        form.Summary(L).Select(line => line.LabelKey).ShouldBe(["Buckets.Limit.Summary.Bucket", "Buckets.Limit.Summary.GoalCurrent", "Buckets.Limit.Summary.GoalNew"]);
        form.Summary(L)[1].Value.ShouldBe("No goal date");
        form.Summary(L)[2].Value.ShouldBe("June 2027");
        form.SummaryNote(L).ShouldBeNull();
        (await form.SendAsync(api.Client, Cancellation)).IsSuccess.ShouldBeTrue();

        api.Sent.ShouldHaveSingleItem().ShouldBe((GoalUri, "{\"targetMonth\":\"2027-06\"}"));
    }

    [Fact]
    public async Task BothChanged_SendTheLimitFirst_ThenTheGoal()
    {
        var api = new FakeApi();
        var form = Form(limit: null);
        form.LimitText = "5000";
        form.GoalMonth = M(2027, 6);
        var id = form.Id;

        form.Summary(L).Select(line => line.LabelKey).ShouldBe(
        [
            "Buckets.Limit.Summary.Bucket", "Buckets.Limit.Summary.Current", "Buckets.Limit.Summary.New", "Buckets.Limit.Summary.From",
            "Buckets.Limit.Summary.GoalCurrent", "Buckets.Limit.Summary.GoalNew",
        ]);
        form.Summary(L).ShouldAllBe(line => !L[line.LabelKey].ResourceNotFound);
        (await form.SendAsync(api.Client, Cancellation)).IsSuccess.ShouldBeTrue();

        api.Sent.Count.ShouldBe(2);
        api.Sent[0].Uri.ShouldEndWith("/limit");
        api.Sent[0].Body.ShouldContain(id.ToString("D"));
        api.Sent[1].ShouldBe((GoalUri, "{\"targetMonth\":\"2027-06\"}"));
        form.SentAnything.ShouldBeTrue();
        form.LimitSavedWithoutGoal.ShouldBeFalse();
    }

    [Fact]
    public async Task ClearingTheGoal_SendsNoMonth()
    {
        var api = new FakeApi();
        var form = Form(limit: 5000m, goal: M(2027, 6));
        form.GoalMonth = null;

        form.Summary(L)[^1].Value.ShouldBe("No goal date");
        await form.SendAsync(api.Client, Cancellation);

        api.Sent.ShouldHaveSingleItem().ShouldBe((GoalUri, "{\"targetMonth\":null}"));
    }

    [Fact]
    public void NothingChanged_IsRefused()
    {
        var form = Form(limit: 5000m, goal: M(2027, 6));

        form.Errors.ShouldHaveSingleItem().Value.Code.ShouldBe("input.limit_unchanged");
        form.Check().Request.ShouldBeNull();
        form.SentAnything.ShouldBeFalse();
    }

    [Fact]
    public void ANoteWithoutALimitChange_IsRefused_AlsoWhenTheGoalChanges()
    {
        var form = Form(limit: 5000m);
        form.Note = "Cap";
        form.Errors.ShouldHaveSingleItem().Value.Code.ShouldBe("input.note_without_limit");

        form.GoalMonth = M(2027, 6);
        form.Errors.ShouldHaveSingleItem().Key.ShouldBe(BucketLimitForm.NoteField);

        form.LimitText = "6000";
        form.ToRequest().Limit!.Note.ShouldBe("Cap");
    }

    [Fact]
    public void APastStoredMonth_MayStayUnchanged_ButANewPastMonthIsRefused()
    {
        var form = Form(limit: 5000m, goal: M(2026, 9));
        form.LimitText = "6000";
        form.ToRequest().Goal.ShouldBeNull();

        form.GoalMonth = M(2026, 10);
        form.Errors.ShouldHaveSingleItem().Key.ShouldBe(BucketLimitForm.GoalField);
        form.Errors[BucketLimitForm.GoalField].Code.ShouldBe("goal.month_past");

        form.GoalMonth = M(2026, 11);
        form.ToRequest().Goal.ShouldBe(new SetBucketGoalRequest(M(2026, 11)));
    }

    [Fact]
    public void AGoalWithoutAnyLimit_IsRefused_ButClearingTheKeptOneIsNot()
    {
        var form = Form(limit: null);
        form.GoalMonth = M(2027, 6);
        form.Errors.ShouldHaveSingleItem().Key.ShouldBe(BucketLimitForm.GoalField);
        form.Errors[BucketLimitForm.GoalField].Code.ShouldBe("goal.limit_required");

        var kept = Form(limit: null, goal: M(2027, 6));
        kept.GoalMonth = null;
        kept.ToRequest().ShouldBe(new BucketLimitChanges(null, new SetBucketGoalRequest()));
    }

    [Fact]
    public async Task RemovingTheLimit_SendsNoGoal_AndSaysTheGoalDateStays()
    {
        var api = new FakeApi();
        var form = Form(limit: 5000m, goal: M(2027, 6));
        form.GoalMonth = M(2027, 9);
        form.NoLimit = true;

        form.SummaryNote(L)!.ShouldContain("June 2027");
        form.Summary(L).Select(line => line.LabelKey).ShouldNotContain("Buckets.Limit.Summary.GoalNew");
        await form.SendAsync(api.Client, Cancellation);

        api.Sent.ShouldHaveSingleItem().Uri.ShouldEndWith("/limit");
    }

    [Fact]
    public async Task ARefusedGoalAfterASavedLimit_IsToldApart_AndARetrySendsOnlyTheGoal()
    {
        var api = new FakeApi();
        api.Answer(null, "goal.limit_required");
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        form.Note = "Cap";
        form.GoalMonth = M(2027, 6);
        var id = form.Id;

        var result = await form.SendAsync(api.Client, Cancellation);

        result.ErrorCode.ShouldBe("goal.limit_required");
        form.LimitSavedWithoutGoal.ShouldBeTrue();
        form.CanRetry(result.ErrorCode!).ShouldBeTrue();
        form.CurrentLimit.ShouldBe(Money.From(6000m, Currency.Pln));
        form.Note.ShouldBeNull();
        form.Id.ShouldNotBe(id);
        form.ToRequest().ShouldBe(new BucketLimitChanges(null, new SetBucketGoalRequest(M(2027, 6))));

        api.Sent.Clear();
        (await form.SendAsync(api.Client, Cancellation)).IsSuccess.ShouldBeTrue();
        api.Sent.ShouldHaveSingleItem().Uri.ShouldBe(GoalUri);
        form.LimitSavedWithoutGoal.ShouldBeFalse();
    }

    [Fact]
    public async Task GoingBackAfterASavedLimit_StartsFromIt_AndAnotherLimitHasANewId()
    {
        var api = new FakeApi();
        api.Answer(null, "goal.limit_required");
        var form = Form(limit: null);
        form.LimitText = "5000";
        form.GoalMonth = M(2027, 6);
        var first = form.Id;
        await form.SendAsync(api.Client, Cancellation);

        form.CanRemove.ShouldBeTrue();
        form.LimitText = "7000";

        var request = form.ToRequest().Limit!;
        request.Id.ShouldBe(form.Id);
        request.Id.ShouldNotBe(first);
        form.Summary(L)[1].Value.ShouldBe(MoneyFormatter.Format(Money.From(5000m, Currency.Pln), English));
    }

    [Theory]
    [InlineData(ApiClient.ApiUnreachable)]
    [InlineData(ApiClient.ServerError)]
    [InlineData(ApiClient.UnexpectedResponse)]
    public async Task ALostAnswerToTheLimit_IsRetriedWithTheSameIdAndBody_AndNoGoalIsSentBeforeIt(string code)
    {
        var api = new FakeApi();
        api.Answer(code);
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        form.GoalMonth = M(2027, 6);

        var result = await form.SendAsync(api.Client, Cancellation);

        result.ErrorCode.ShouldBe(code);
        form.CanRetry(code).ShouldBeTrue();
        form.SentAnything.ShouldBeTrue();
        form.LimitSavedWithoutGoal.ShouldBeFalse();
        var lost = api.Sent.ShouldHaveSingleItem();

        api.Sent.Clear();
        await form.SendAsync(api.Client, Cancellation);
        api.Sent[0].ShouldBe(lost);
        api.Sent[1].ShouldBe((GoalUri, "{\"targetMonth\":\"2027-06\"}"));
    }

    [Theory]
    [InlineData(ApiClient.ApiUnreachable)]
    [InlineData(ApiClient.ServerError)]
    [InlineData(ApiClient.UnexpectedResponse)]
    public async Task ALostAnswerToTheGoalAfterASavedLimit_IsToldAsUnknown(string code)
    {
        var api = new FakeApi();
        api.Answer(null, code);
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        form.GoalMonth = M(2027, 6);
        form.GoalFailureKey.ShouldBeNull();

        var result = await form.SendAsync(api.Client, Cancellation);

        form.LimitSavedWithoutGoal.ShouldBeTrue();
        form.CanRetry(result.ErrorCode!).ShouldBeTrue();
        form.GoalFailureKey.ShouldBe("Buckets.Limit.GoalUnknown");
        L["Buckets.Limit.GoalUnknown"].ResourceNotFound.ShouldBeFalse();
    }

    [Fact]
    public async Task ARefusedGoalAfterASavedLimit_IsToldAsNotSaved_UntilAnAnswerIsLost()
    {
        var api = new FakeApi();
        api.Answer(null, "bucket.archived", ApiClient.ApiUnreachable, "bucket.archived");
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        form.GoalMonth = M(2027, 6);

        await form.SendAsync(api.Client, Cancellation);
        form.GoalFailureKey.ShouldBe("Buckets.Limit.GoalNotSaved");
        L["Buckets.Limit.GoalNotSaved"].ResourceNotFound.ShouldBeFalse();

        await form.SendAsync(api.Client, Cancellation);
        form.GoalFailureKey.ShouldBe("Buckets.Limit.GoalUnknown");

        // The lost write may have landed, so a later refusal does not show that the date is not saved.
        await form.SendAsync(api.Client, Cancellation);
        form.GoalFailureKey.ShouldBe("Buckets.Limit.GoalUnknown");

        (await form.SendAsync(api.Client, Cancellation)).IsSuccess.ShouldBeTrue();
        form.GoalFailureKey.ShouldBeNull();
    }

    [Fact]
    public async Task ALostAnswerToTheLimit_IsSentAgain_AlsoWhenChangedBack()
    {
        var api = new FakeApi();
        api.Answer(ApiClient.ApiUnreachable);
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        form.GoalMonth = M(2027, 6);
        var id = form.Id;
        form.LimitMayDiffer.ShouldBeFalse();
        await form.SendAsync(api.Client, Cancellation);

        form.LimitText = "5000";

        form.LimitMayDiffer.ShouldBeTrue();
        form.ToRequest().ShouldBe(new BucketLimitChanges(
            new SetBucketLimitRequest(id, Today, Money.From(5000m, Currency.Pln), null), new SetBucketGoalRequest(M(2027, 6))));
    }

    [Fact]
    public async Task ARefusalAfterALostAnswerToTheLimit_StillSendsTheLimit()
    {
        var api = new FakeApi();
        api.Answer(ApiClient.ServerError, "entry.id_reused");
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        var id = form.Id;
        await form.SendAsync(api.Client, Cancellation);
        form.LimitText = "5000";
        (await form.SendAsync(api.Client, Cancellation)).ErrorCode.ShouldBe("entry.id_reused");

        form.ToRequest().Limit.ShouldBe(new SetBucketLimitRequest(id, Today, Money.From(5000m, Currency.Pln), null));
    }

    [Fact]
    public async Task ALimitSavedAfterALostAnswer_IsNotSentAgain()
    {
        var api = new FakeApi();
        api.Answer(ApiClient.ApiUnreachable, null, "bucket.archived");
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        form.GoalMonth = M(2027, 6);
        await form.SendAsync(api.Client, Cancellation);
        await form.SendAsync(api.Client, Cancellation);

        form.LimitMayDiffer.ShouldBeFalse();
        form.ToRequest().ShouldBe(new BucketLimitChanges(null, new SetBucketGoalRequest(M(2027, 6))));
    }

    [Fact]
    public async Task ALostAnswerToAFirstLimit_OffersNoLimit_AndSendsTheRemovalWithTheSameId()
    {
        var api = new FakeApi();
        api.Answer(ApiClient.UnexpectedResponse);
        var form = Form(limit: null);
        form.LimitText = "5000";
        var id = form.Id;
        await form.SendAsync(api.Client, Cancellation);

        form.CanRemove.ShouldBeTrue();
        form.NoLimit = true;

        form.ToRequest().ShouldBe(new BucketLimitChanges(new SetBucketLimitRequest(id, Today, null, null), null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARemovalWithAChangedGoalDate_SaysThatTheChangeIsNotSaved_AndThatTheStoredOneStays(bool cleared)
    {
        var form = Form(limit: 5000m, goal: M(2027, 6));
        form.GoalMonth = cleared ? null : M(2027, 9);
        form.NoLimit = true;

        form.SummaryNote(L).ShouldBe(
            "The goal date change is not saved, because a goal date needs a limit. The stored goal date, June 2027, stays and counts again when a limit is set.");
    }

    [Fact]
    public void ARemovalWithANewGoalDate_SaysThatItIsNotSaved()
    {
        var form = Form(limit: 5000m);
        form.GoalMonth = M(2027, 9);
        form.NoLimit = true;

        form.SummaryNote(L).ShouldBe("The goal date change is not saved, because a goal date needs a limit.");
    }

    [Fact]
    public void ARemovalWithAnUnchangedGoalDate_SaysOnlyThatItStays()
    {
        var form = Form(limit: 5000m, goal: M(2027, 6));
        form.NoLimit = true;

        form.SummaryNote(L).ShouldBe("The goal date, June 2027, stays and counts again when a limit is set.");
    }

    [Fact]
    public async Task ARefusedLimit_SendsNoGoal_AndOffersNoRetry()
    {
        var api = new FakeApi();
        api.Answer("plan.past_period_changed");
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        form.GoalMonth = M(2027, 6);

        var result = await form.SendAsync(api.Client, Cancellation);

        result.IsSuccess.ShouldBeFalse();
        form.CanRetry(result.ErrorCode!).ShouldBeFalse();
        form.LimitSavedWithoutGoal.ShouldBeFalse();
        api.Sent.ShouldHaveSingleItem().Uri.ShouldEndWith("/limit");
    }

    [Fact]
    public async Task ALostAnswerToTheGoal_IsSentAgain_AlsoWhenChangedBack()
    {
        var api = new FakeApi();
        api.Answer(ApiClient.ApiUnreachable);
        var form = Form(limit: 5000m, goal: M(2027, 6));
        form.GoalMonth = M(2027, 9);
        await form.SendAsync(api.Client, Cancellation);

        form.GoalMonth = M(2027, 6);

        form.ToRequest().ShouldBe(new BucketLimitChanges(null, new SetBucketGoalRequest(M(2027, 6))));
    }

    [Theory]
    [InlineData(null, 9)]
    [InlineData(6, 9)]
    [InlineData(6, 6)]
    public async Task ARemovalAfterALostAnswerToTheGoal_SaysThatItIsNotKnownWhetherItWasSaved(int? stored, int chosen)
    {
        var api = new FakeApi();
        api.Answer(ApiClient.ApiUnreachable);
        var form = Form(limit: 5000m, goal: stored is { } month ? M(2027, month) : null);
        form.GoalMonth = M(2027, 9);
        await form.SendAsync(api.Client, Cancellation);

        form.GoalMonth = M(2027, chosen);
        form.NoLimit = true;

        form.ToRequest().Goal.ShouldBeNull();
        form.SummaryNote(L).ShouldBe(
            "It is not known whether the goal date was saved, and it is not sent now. A stored goal date stays and counts again when a limit is set.");
    }

    [Fact]
    public async Task ARemovalAfterASavedLimitAndALostGoal_DoesNotOfferToSendTheGoalAgain()
    {
        var api = new FakeApi();
        api.Answer(null, ApiClient.ApiUnreachable);
        var form = Form(limit: 5000m);
        form.LimitText = "6000";
        form.GoalMonth = M(2027, 6);
        await form.SendAsync(api.Client, Cancellation);
        form.GoalFailureKey.ShouldBe("Buckets.Limit.GoalUnknown");

        form.NoLimit = true;

        form.GoalFailureKey.ShouldBeNull();
        form.ToRequest().Goal.ShouldBeNull();
    }

    [Fact]
    public async Task ALostGoal_ChangedBackToAPassedMonth_IsNotOfferedToBeSentAgain()
    {
        var api = new FakeApi();
        api.Answer(null, ApiClient.ApiUnreachable);
        var passed = YearMonth.FromDate(Today.AddMonths(-1));
        var form = Form(limit: 5000m, goal: passed);
        form.LimitText = "6000";
        form.GoalMonth = M(2027, 6);
        await form.SendAsync(api.Client, Cancellation);
        form.GoalFailureKey.ShouldBe("Buckets.Limit.GoalUnknown");

        form.GoalMonth = passed;
        form.LimitText = "7000";

        form.ToRequest().Goal.ShouldBeNull();
        form.GoalFailureKey.ShouldBe("Buckets.Limit.GoalUnknownPassed");
        L["Buckets.Limit.GoalUnknownPassed"].Value.ShouldBe(
            "It is not known whether the goal date was saved. The month chosen now has passed, so it is not sent; choose another month to send it.");

        form.GoalMonth = M(2027, 9);

        form.ToRequest().Goal.ShouldBe(new SetBucketGoalRequest(M(2027, 9)));
        form.GoalFailureKey.ShouldBe("Buckets.Limit.GoalUnknown");
    }

    [Fact]
    public async Task ALostGoalAlone_ChangedBackToAPassedMonth_IsToldAsUnknown()
    {
        var api = new FakeApi();
        api.Answer(ApiClient.ApiUnreachable);
        var passed = YearMonth.FromDate(Today.AddMonths(-1));
        var form = Form(limit: 5000m, goal: passed);
        form.GoalMonth = M(2027, 6);
        await form.SendAsync(api.Client, Cancellation);
        form.GoalFailureKey.ShouldBeNull();

        form.GoalMonth = passed;
        form.LimitText = "6000";

        form.ToRequest().Goal.ShouldBeNull();
        form.GoalFailureKey.ShouldBe("Buckets.Limit.GoalUnknownPassed");
    }

    [Fact]
    public async Task ARefusedGoal_ChangedBack_HasNothingToSend()
    {
        var api = new FakeApi();
        api.Answer("bucket.archived");
        var form = Form(limit: 5000m, goal: M(2027, 6));
        form.GoalMonth = M(2027, 9);
        await form.SendAsync(api.Client, Cancellation);

        form.GoalMonth = M(2027, 6);

        form.Errors.ShouldHaveSingleItem().Value.Code.ShouldBe("input.limit_unchanged");
    }

    private static BucketLimitForm Form(decimal? limit, decimal netContributed = 0m, CultureInfo? culture = null, YearMonth? goal = null)
    {
        var bucket = Holiday;
        var summary = new BucketSummaryDto(bucket.Id, bucket.Name, bucket.Currency, bucket.Kind, null, bucket.SystemRole,
            Money.From(netContributed, Currency.Pln), Money.From(netContributed, Currency.Pln), Money.Zero(Currency.Pln), 0,
            limit is { } value ? Money.From(value, Currency.Pln) : null, limit is { } cap && netContributed >= cap)
        {
            DueByPlans = Money.Zero(Currency.Pln),
            Shortfall = Money.Zero(Currency.Pln),
            Goal = goal is { } month ? new GoalDto(month) : null,
        };

        return new BucketLimitForm(bucket, summary, Today, culture ?? English);
    }

    private static string GoalUri => Base + "v1/buckets/" + Holiday.Id.ToString("D") + "/goal";

    /// <summary>Records every call and answers 204, or the queued codes in order (<c>null</c> for a success).</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private readonly Queue<string?> answers = new();

        public FakeApi() => Client = new BucketsClient(new ApiClient(new HttpClient(this) { BaseAddress = new Uri(Base) }));

        public BucketsClient Client { get; }

        public List<(string Uri, string Body)> Sent { get; } = [];

        public void Answer(params string?[] codes)
        {
            foreach (var code in codes)
            {
                answers.Enqueue(code);
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent.Add((request.RequestUri!.ToString(), await request.Content!.ReadAsStringAsync(cancellationToken)));
            var code = answers.Count > 0 ? answers.Dequeue() : null;
            return code switch
            {
                null => new HttpResponseMessage(HttpStatusCode.NoContent),
                ApiClient.ApiUnreachable => throw new HttpRequestException("offline"),
                ApiClient.UnexpectedResponse => new HttpResponseMessage(HttpStatusCode.BadGateway),
                _ => new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
                {
                    Content = new StringContent("{\"code\":\"" + code + "\"}", System.Text.Encoding.UTF8, "application/problem+json"),
                },
            };
        }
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
