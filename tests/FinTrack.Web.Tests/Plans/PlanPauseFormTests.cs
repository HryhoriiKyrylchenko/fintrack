using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Web.Plans;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>The pause dialog (plan 1b step 14): a new pause, a change of one, and a resume, which is a change that sets the pause's last month.</summary>
public class PlanPauseFormTests
{
    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void ANewPause_StartsInTheCurrentMonth_UntilChanged_InShiftMode()
    {
        var form = New([]);

        form.Kind.ShouldBe(PlanPauseKind.New);
        form.From.ShouldBe(M(2026, 11));
        form.To.ShouldBeNull();
        form.Mode.ShouldBe(PauseMode.Shift);
    }

    [Fact]
    public void ANewPause_BuildsTheRequest_WithEveryField()
    {
        var form = New([]);
        form.From = M(2026, 12);
        form.To = M(2027, 2);
        form.Mode = PauseMode.Skip;
        form.Note = "Trip";

        var request = form.ToPauseRequest();

        request.Id.ShouldBe(form.Id);
        request.From.ShouldBe(M(2026, 12));
        request.To.ShouldBe(M(2027, 2));
        request.Mode.ShouldBe(PauseMode.Skip);
        request.OccurredOn.ShouldBe(Today);
        request.Note.ShouldBe("Trip");
        form.Id.Version.ShouldBe(7);
        form.ToPauseRequest().Id.ShouldBe(request.Id);
    }

    [Fact]
    public void APauseUntilChanged_HasNoLastMonth() =>
        New([]).ToPauseRequest().To.ShouldBeNull();

    [Fact]
    public void ALastMonthBeforeTheFirst_IsMonthsInvalid_AndTheSameMonthIsFine()
    {
        var form = New([]);
        form.From = M(2026, 12);
        form.To = M(2026, 11);

        form.Errors.Keys.ShouldBe([PlanField.To]);
        form.Errors[PlanField.To].Code.ShouldBe("plan.months_invalid");

        form.To = M(2026, 12);
        form.IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(2026, 12, 2027, 1, true)]
    [InlineData(2026, 12, 2026, 12, false)]
    [InlineData(2027, 3, 2027, 5, true)]
    [InlineData(2027, 4, 2027, 5, false)]
    [InlineData(2026, 11, 2026, 12, false)]
    [InlineData(2026, 10, 2027, 1, true)]
    public void ANewPause_CannotShareAMonthWithAnotherPause(int fromYear, int fromMonth, int toYear, int toMonth, bool overlaps)
    {
        var form = New([Pause(M(2027, 1), M(2027, 3))]);
        form.From = M(fromYear, fromMonth);
        form.To = M(toYear, toMonth);

        form.IsValid.ShouldBe(!overlaps);
        if (overlaps)
        {
            form.Errors[PlanField.To].Code.ShouldBe("plan.pause_overlaps");
        }
    }

    [Fact]
    public void APauseUntilChanged_OverlapsEveryLaterPause_AndNotAnEarlierOne()
    {
        var form = New([Pause(M(2027, 1), M(2027, 3))]);
        form.From = M(2026, 12);
        form.To = null;
        form.Errors[PlanField.To].Code.ShouldBe("plan.pause_overlaps");

        form.From = M(2027, 4);
        form.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void AnotherPauseWithoutAnEnd_OverlapsEveryLaterMonth()
    {
        var form = New([Pause(M(2027, 1), null)]);
        form.From = M(2027, 6);
        form.To = M(2027, 7);

        form.Errors[PlanField.To].Code.ShouldBe("plan.pause_overlaps");

        form.From = M(2026, 11);
        form.To = M(2026, 12);
        form.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void AChange_StartsFromThePausesValues()
    {
        var pause = Pause(M(2026, 12), M(2027, 2), PauseMode.Skip);

        var form = Change(pause, [pause]);

        form.Kind.ShouldBe(PlanPauseKind.Change);
        form.From.ShouldBe(M(2026, 12));
        form.To.ShouldBe(M(2027, 2));
        form.Mode.ShouldBe(PauseMode.Skip);
    }

    [Fact]
    public void AChange_NeverOverlapsItself_ButOverlapsAnotherPause()
    {
        var own = Pause(M(2026, 12), M(2027, 2));
        var other = Pause(M(2027, 5), M(2027, 6));
        var form = Change(own, [own, other]);

        form.IsValid.ShouldBeTrue();

        form.To = M(2027, 5);
        form.Errors[PlanField.To].Code.ShouldBe("plan.pause_overlaps");
    }

    [Fact]
    public void AChange_BuildsAChangeRequest_WithThePausesFirstMonthAndTheChosenValues()
    {
        var pause = Pause(M(2026, 12), M(2027, 2));
        var form = Change(pause, [pause]);
        form.To = M(2027, 4);
        form.Mode = PauseMode.Skip;

        var request = form.ToChangeRequest();

        request.Id.ShouldBe(form.Id);
        request.From.ShouldBe(M(2026, 12));
        request.To.ShouldBe(M(2027, 4));
        request.Mode.ShouldBe(PauseMode.Skip);
        request.OccurredOn.ShouldBe(Today);
    }

    [Fact]
    public void TheWrongRequestKind_IsABug()
    {
        var pause = Pause(M(2026, 12), M(2027, 2));

        Should.Throw<InvalidOperationException>(() => New([]).ToChangeRequest());
        Should.Throw<InvalidOperationException>(() => Change(pause, [pause]).ToPauseRequest());
    }

    [Fact]
    public void ARequestOfAnInvalidForm_IsABug()
    {
        var form = New([]);
        form.To = M(2020, 1);

        Should.Throw<InvalidOperationException>(() => form.ToPauseRequest());
        Should.Throw<InvalidOperationException>(() => form.Summary(L));
    }

    [Fact]
    public void Resume_PaysAgainFromTheCurrentMonth_WhenThePauseBeganEarlier()
    {
        var pause = Pause(M(2026, 9), null);

        Resume(pause).ResumeFrom.ShouldBe(M(2026, 11));
    }

    [Theory]
    [InlineData(2026, 11, 2026, 12)]
    [InlineData(2026, 12, 2027, 1)]
    [InlineData(2027, 3, 2027, 4)]
    public void Resume_PaysAgainFromTheMonthAfterTheStart_WhenThePauseBeginsNowOrLater(int year, int month, int expectedYear, int expectedMonth) =>
        Resume(Pause(M(year, month), null)).ResumeFrom.ShouldBe(M(expectedYear, expectedMonth));

    [Fact]
    public void Resume_EndsThePauseTheMonthBefore_KeepingItsFirstMonthAndMode()
    {
        var pause = Pause(M(2026, 9), null, PauseMode.Skip);
        var form = Resume(pause);

        var request = form.ToChangeRequest();

        request.Id.ShouldBe(form.Id);
        request.From.ShouldBe(M(2026, 9));
        request.To.ShouldBe(M(2026, 10));
        request.Mode.ShouldBe(PauseMode.Skip);
        request.OccurredOn.ShouldBe(Today);
        form.LastPausedMonth.ShouldBe(M(2026, 10));
    }

    [Theory]
    [InlineData(2026, 11, 2026, 11)]
    [InlineData(2026, 10, 2026, 10)]
    public void Resume_ThatWouldNotShortenThePause_IsRefused(int fromYear, int fromMonth, int toYear, int toMonth)
    {
        var pause = Pause(M(fromYear, fromMonth), M(toYear, toMonth));
        var form = Resume(pause);
        form.ResumeFrom = pause.To!.Value.Next();

        form.Errors.Keys.ShouldBe([PlanField.ResumeFrom]);
        form.Errors[PlanField.ResumeFrom].Code.ShouldBe("input.resume_unchanged");
        Should.Throw<InvalidOperationException>(() => form.ToChangeRequest());
    }

    [Fact]
    public void Resume_OfAPauseThatEndsLater_ShortensIt()
    {
        var form = Resume(Pause(M(2026, 11), M(2027, 2)));

        form.IsValid.ShouldBeTrue();
        form.ToChangeRequest().To.ShouldBe(M(2026, 11));
    }

    [Fact]
    public void Resume_AcrossTheTurnOfAYear_EndsInDecember()
    {
        var form = Resume(Pause(M(2026, 9), null));
        form.ResumeFrom = M(2027, 1);

        form.ToChangeRequest().To.ShouldBe(M(2026, 12));
    }

    [Theory]
    [InlineData(2026, 8, false)]
    [InlineData(2026, 9, false)]
    [InlineData(2026, 10, true)]
    [InlineData(2026, 11, true)]
    public void Resume_MustLeaveAtLeastTheFirstPausedMonth(int year, int month, bool valid)
    {
        var form = Resume(Pause(M(2026, 9), null));
        form.ResumeFrom = M(year, month);

        form.IsValid.ShouldBe(valid);
        if (!valid)
        {
            form.Errors[PlanField.ResumeFrom].Code.ShouldBe("plan.months_invalid");
        }
    }

    [Fact]
    public void Resume_CannotExtendThePauseIntoAnotherPause()
    {
        var own = Pause(M(2026, 11), M(2026, 12));
        var later = Pause(M(2027, 1), null);
        var form = Resume(own, [own, later]);
        form.ResumeFrom = M(2027, 3);

        form.Errors[PlanField.ResumeFrom].Code.ShouldBe("plan.pause_overlaps");

        form.ResumeFrom = M(2026, 12);
        form.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void TheSummaries_ReadTheMonthsAndTheMode()
    {
        var form = New([]);
        form.To = M(2027, 1);
        form.Mode = PauseMode.Skip;
        form.Summary(L).Select(line => (line.LabelKey, line.Value)).ShouldBe(
        [
            ("Plans.Summary.Plan", "Holiday: PLN\u00A0500.00 a month from November 2026"),
            ("Plans.Summary.PauseFrom", "November 2026"),
            ("Plans.Summary.PauseTo", "January 2027"),
            ("Plans.Summary.PauseMode", "Skip: the paused months are dropped, the plan keeps its end."),
        ]);

        form.To = null;
        form.Mode = PauseMode.Shift;
        var lines = form.Summary(L);
        lines.Single(line => line.LabelKey == "Plans.Summary.PauseTo").Value.ShouldBe("Until changed");
        lines.Single(line => line.LabelKey == "Plans.Summary.PauseMode").Value.ShouldStartWith("Shift:");

        var resume = Resume(Pause(M(2026, 9), null));
        resume.Summary(L).Select(line => (line.LabelKey, line.Value)).ShouldBe(
        [
            ("Plans.Summary.Plan", "Holiday: PLN\u00A0500.00 a month from November 2026"),
            ("Plans.Summary.PauseNow", "Paused from September 2026, until changed, the end moves later"),
            ("Plans.Summary.ResumeFrom", "November 2026"),
        ]);
    }

    [Fact]
    public async Task Send_OfANewPause_PostsToThePausesRoute()
    {
        var plan = Plan();
        var form = PlanPauseForm.ForNew(Row(plan), [], Today, English);

        await form.SendAsync(Client(sent), Cancellation);

        var call = sent.ShouldHaveSingleItem();
        call.Uri.ShouldBe(Base + "v1/plans/" + plan.Id.ToString("D") + "/pauses");
        call.Body!.ShouldContain("\"id\":\"" + form.Id.ToString("D") + "\"");
    }

    [Fact]
    public async Task Send_OfAChangeOrAResume_PostsToThatPausesRoute()
    {
        var plan = Plan();
        var pause = Pause(M(2026, 9), null);

        await PlanPauseForm.ForChange(Row(plan), pause, [pause], Today, English).SendAsync(Client(sent), Cancellation);
        await PlanPauseForm.ForResume(Row(plan), pause, [pause], Today, English).SendAsync(Client(sent), Cancellation);

        sent.Select(call => call.Uri).ShouldBe(
        [
            Base + "v1/plans/" + plan.Id.ToString("D") + "/pauses/" + pause.Id.ToString("D"),
            Base + "v1/plans/" + plan.Id.ToString("D") + "/pauses/" + pause.Id.ToString("D"),
        ]);
    }

    private static PlanPauseForm New(IReadOnlyList<PlanPauseDto> pauses) => PlanPauseForm.ForNew(Row(Plan()), pauses, Today, English);

    private static PlanPauseForm Change(PlanPauseDto pause, IReadOnlyList<PlanPauseDto> pauses) => PlanPauseForm.ForChange(Row(Plan()), pause, pauses, Today, English);

    private static PlanPauseForm Resume(PlanPauseDto pause, IReadOnlyList<PlanPauseDto>? pauses = null) =>
        PlanPauseForm.ForResume(Row(Plan()), pause, pauses ?? [pause], Today, English);
}
