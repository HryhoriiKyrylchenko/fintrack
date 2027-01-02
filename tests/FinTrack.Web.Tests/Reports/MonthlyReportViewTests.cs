using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Reports;
using MudBlazor;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;
using static FinTrack.Web.Tests.Reports.ReportTestSupport;

namespace FinTrack.Web.Tests.Reports;

/// <summary>
/// The monthly report's view (plan 2 step 9): the current month's wording, the converted summary's states, the empty state, the
/// sections' groups and plans. Every figure shown is the Api's; the view only words and places them.
/// </summary>
public class MonthlyReportViewTests
{
    [Fact]
    public void APastMonth_IsHeadedByItsMonth_WithTheAsKnownCaptionOnly()
    {
        var view = new MonthlyReportView(Report(October));

        view.IsCurrentMonth.ShouldBeFalse();
        view.Heading(L, English).ShouldBe("October 2026");
        view.Captions(L, English).ShouldBe(
        [
            "As known on 11/29/2026: every correction made since is included, so the figures of a past month can change when an entry is dated back or reversed.",
        ]);
        view.StartLabel(L, English).ShouldBe("Start (9/30/2026)");
        view.EndLabel(L, English).ShouldBe("End of month (10/31/2026)");
    }

    [Fact]
    public void TheCurrentMonth_ReadsSoFar_SaysWhichDaysItCovers_AndEndsToday()
    {
        var view = new MonthlyReportView(Report(November));

        view.IsCurrentMonth.ShouldBeTrue();
        view.Heading(L, English).ShouldBe("November 2026 so far");
        view.Captions(L, English).ShouldBe(
        [
            "As known on 11/29/2026: every correction made since is included, so the figures of a past month can change when an entry is dated back or reversed.",
            "From 11/1/2026 through today, 11/29/2026.",
        ]);
        view.StartLabel(L, English).ShouldBe("Start (10/31/2026)");
        view.EndLabel(L, English).ShouldBe("Today (11/29/2026)");
    }

    [Fact]
    public void DaysAndMonths_FollowTheOwnersLocale()
    {
        var view = new MonthlyReportView(Report(November));

        view.Heading(L, Polish).ShouldBe(new DateOnly(2026, 11, 1).ToString("Y", Polish) + " so far");
        view.EndLabel(L, Polish).ShouldBe("Today (29.11.2026)");
    }

    [Fact]
    public void APointWithARateDate_ShowsTheApisAmount_AndTheRatesItUsed()
    {
        var view = new MonthlyReportView(Report(start: Converted(4321.09m, new DateOnly(2026, 9, 30))));

        var start = view.Start(L, English);

        start.Amount.ShouldBe(Pln(4321.09m));
        start.IsUnavailable.ShouldBeFalse();
        start.Note.ShouldBe("Rates of 9/30/2026.");
    }

    [Fact]
    public void APointWithoutARateDate_SaysNoConversionWasNeeded()
    {
        var view = new MonthlyReportView(Report(end: Converted(77.70m, null)));

        var end = view.End(L, English);

        end.Amount.ShouldBe(Pln(77.70m));
        end.Note.ShouldBe("No conversion needed.");
    }

    [Fact]
    public void APointWithoutARate_IsNotAvailable_NamesItsDay_AndSaysTheSectionsAreComplete()
    {
        var view = new MonthlyReportView(Report(end: Gap(), noChange: true));

        var end = view.End(L, English);

        end.Amount.ShouldBeNull();
        end.IsUnavailable.ShouldBeTrue();
        end.Note.ShouldBe("No exchange rate is known for 10/31/2026, so this total cannot be shown. The figures per currency below are complete.");
        view.Start(L, English).IsUnavailable.ShouldBeFalse();
    }

    [Fact]
    public void APointWithoutAmountOrReason_IsReadAsAMissingRate()
    {
        var view = new MonthlyReportView(Report(end: new ConvertedTotalDto(null, null, null), noChange: true));

        var end = view.End(L, English);

        end.IsUnavailable.ShouldBeTrue();
        end.Note.ShouldBe("No exchange rate is known for 10/31/2026, so this total cannot be shown. The figures per currency below are complete.");
    }

    [Fact]
    public void APointWithAnotherReason_ShowsThatReasonsText()
    {
        var view = new MonthlyReportView(Report(start: Gap("server.error"), noChange: true));

        var start = view.Start(L, English);

        start.Amount.ShouldBeNull();
        start.Note.ShouldBe(L["Error.server.error"].Value);
    }

    [Fact]
    public void TheChange_IsTheApis_AndSaysItIncludesTheRates_WhenARateWasUsed()
    {
        var view = new MonthlyReportView(Report(start: Converted(10m, new DateOnly(2026, 9, 30)), end: Converted(5m, null), change: Pln(-5m)));

        var change = view.Change(L);

        change.Amount.ShouldBe(Pln(-5m));
        change.Note.ShouldBe("Includes the change in exchange rates.");
    }

    [Fact]
    public void TheChange_SaysNothingAboutRates_WhenNoneWasUsed()
    {
        var view = new MonthlyReportView(Report(start: Converted(10m, null), end: Converted(30m, null), change: Pln(20m)));

        var change = view.Change(L);

        change.Amount.ShouldBe(Pln(20m));
        change.Note.ShouldBeNull();
    }

    [Fact]
    public void WithoutAChangeFromTheApi_TheChangeIsNotAvailable_EvenWhenBothPointsHaveAnAmount()
    {
        var view = new MonthlyReportView(Report(start: Converted(10m, null), end: Converted(30m, null), noChange: true));

        var change = view.Change(L);

        change.Amount.ShouldBeNull();
        change.IsUnavailable.ShouldBeTrue();
        change.Note.ShouldBe("Not available. It is shown when both totals are.");
    }

    [Fact]
    public void TheSummary_IsTitledWithTheReportingCurrency() =>
        new MonthlyReportView(Report()).SummaryTitle(L).ShouldBe("Net worth in PLN");

    [Fact]
    public void APastMonthWithoutSections_IsEmpty_AndOffersTheCurrentMonth()
    {
        var view = new MonthlyReportView(Report(October, sections: []));

        view.IsEmpty.ShouldBeTrue();
        view.EmptyTitle(L, English).ShouldBe("Nothing to report for October 2026");
        view.EmptyActionText(L, English).ShouldBe("Show November 2026");
        view.EmptyActionHref("reports?month=2026-10").ShouldBe("reports?month=2026-11");
    }

    [Fact]
    public void TheCurrentMonthWithoutSections_IsEmpty_AndOffersToAddAnEntry()
    {
        var view = new MonthlyReportView(Report(November, sections: []));

        view.IsEmpty.ShouldBeTrue();
        view.EmptyActionText(L, English).ShouldBe("Add an entry");
        view.EmptyActionHref("reports?month=2026-11").ShouldBe("entries/new?from=reports%3Fmonth%3D2026-11");
    }

    [Fact]
    public void AReportWithASection_IsNotEmpty() =>
        new MonthlyReportView(Report()).IsEmpty.ShouldBeFalse();

    [Fact]
    public void TheExportButtonsName_StartsWithItsVisibleLabel()
    {
        var view = new MonthlyReportView(Report(October));

        var name = view.ExportName(L, English);

        name.ShouldBe("Export CSV for October 2026");
        name.ShouldStartWith(L["Reports.Monthly.Export"].Value);
    }

    [Fact]
    public void TheSections_KeepTheApisOrder()
    {
        var view = new MonthlyReportView(Report(sections: [Section(Currency.Pln), Section(Currency.Eur), Section(Currency.Usd)]));

        view.Sections.Select(section => section.Currency.Code).ShouldBe(["PLN", "EUR", "USD"]);
    }

    [Fact]
    public void ASection_ShowsEveryLineInItsGroup_ZerosIncluded_WithTheApisAmounts()
    {
        var section = new MonthlySectionView(Section());

        section.Groups.Select(group => group.TitleKey).ShouldBe(
        [
            "Reports.Monthly.Group.IncomeAndSpending",
            "Reports.Monthly.Group.BetweenBuckets",
            "Reports.Monthly.Group.Loans",
            "Reports.Monthly.Group.OpeningAndAdjustments",
        ]);
        section.Groups.SelectMany(group => group.Lines).Select(line => (line.LabelKey, line.Amount.Amount, line.IsPart)).ShouldBe(
        [
            ("Reports.Monthly.Line.Income", 1.01m, false),
            ("Reports.Monthly.Line.Spends", 3.03m, false),
            ("Reports.Monthly.Line.TransfersIn", 4.04m, false),
            ("Reports.Monthly.Line.TransfersOut", 5.05m, false),
            ("Reports.Monthly.Line.LoansOpened", 8.08m, false),
            ("Reports.Monthly.Line.LoansOpenedToOutside", 9.09m, true),
            ("Reports.Monthly.Line.LoansRepaid", 10.10m, false),
            ("Reports.Monthly.Line.LoansRepaidFromOutside", 11.11m, true),
            ("Reports.Monthly.Line.OpeningBalances", 2.02m, false),
            ("Reports.Monthly.Line.AdjustmentsUp", 6.06m, false),
            ("Reports.Monthly.Line.AdjustmentsDown", 7.07m, false),
        ]);
    }

    [Fact]
    public void EveryLabelOfASection_HasAText()
    {
        var section = new MonthlySectionView(Section());

        section.Groups.ShouldAllBe(group => !L[group.TitleKey].ResourceNotFound);
        section.Groups.SelectMany(group => group.Lines).ShouldAllBe(line => !L[line.LabelKey].ResourceNotFound);
    }

    [Theory]
    [InlineData(250.50, Color.Success, true)]
    [InlineData(-0.01, Color.Error, true)]
    [InlineData(0, Color.Default, false)]
    public void TheChangeInNetWorth_HasAnArrowAndAColour_ButZeroHasNoArrow(double change, Color color, bool arrow)
    {
        var section = new MonthlySectionView(Section(change: (decimal)change));

        section.ChangeColor.ShouldBe(color);
        (section.ChangeIcon is not null).ShouldBe(arrow);
    }

    [Fact]
    public void TheArrows_PointUpForARise_AndDownForAFall()
    {
        new MonthlySectionView(Section(change: 1m)).ChangeIcon.ShouldBe(Icons.Material.Outlined.ArrowUpward);
        new MonthlySectionView(Section(change: -1m)).ChangeIcon.ShouldBe(Icons.Material.Outlined.ArrowDownward);
    }

    [Fact]
    public void AForeignSection_ShowsItsConversions_FromTheApi()
    {
        var section = new MonthlySectionView(Section(
            Currency.Eur,
            startConversion: new ConversionDto(Pln(4273.50m), 4.2735m, new DateOnly(2026, 9, 30)),
            endConversion: null));

        section.StartConversionText(L, English).ShouldBe("\u2248 PLN\u00A04,273.50 at the rate of 9/30/2026");
        section.StartConversionText(L, Polish).ShouldBe("\u2248 4\u00A0273,50\u00A0PLN at the rate of 30.09.2026");
        section.EndConversionText(L, English).ShouldBeNull();
    }

    [Fact]
    public void TheWaivedShortfalls_AreTheApisFigure() =>
        new MonthlySectionView(Section()).WaivedText(L, English).ShouldBe("Waived shortfalls in the month: PLN\u00A012.12");

    [Fact]
    public void APlan_IsNamedByItsBucket_AndLinksToItsPage()
    {
        var row = new MonthlySectionView(Section(plans: [ReportPlan("Car fund")])).Plans.ShouldHaveSingleItem();

        row.Name.ShouldBe("Car fund");
        row.Href.ShouldBe("plans/0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b");
        row.Plan.ShortfallCarried.ShouldBe(Pln(150m));
    }

    [Theory]
    [InlineData(PauseMode.Shift, "Plans.Period.Paused", "Paused - end moves")]
    [InlineData(PauseMode.Skip, "Plans.Period.Skipped", "Skipped - end stays")]
    public void APausedPlan_ReusesThePlansPauseLabel_WithAnIcon(PauseMode mode, string key, string text)
    {
        var row = new MonthlyPlanRow(ReportPlan(paused: mode));

        row.PauseLabelKey.ShouldBe(key);
        L[key].Value.ShouldBe(text);
        row.PauseIcon.ShouldNotBeNull();
    }

    [Fact]
    public void APlanWithoutAPause_HasNoLabel()
    {
        var row = new MonthlyPlanRow(ReportPlan());

        row.PauseLabelKey.ShouldBeNull();
        row.PauseIcon.ShouldBeNull();
    }

    [Fact]
    public void ThePlansKeepTheApisOrder()
    {
        var section = new MonthlySectionView(Section(plans: [ReportPlan("Car"), ReportPlan("Holiday"), ReportPlan("Bike")]));

        section.Plans.Select(plan => plan.Name).ShouldBe(["Car", "Holiday", "Bike"]);
    }
}
