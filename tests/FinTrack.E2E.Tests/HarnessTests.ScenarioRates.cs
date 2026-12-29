using FinTrack.E2E.Tests.Harness;
using FinTrack.E2E.Tests.Scenario;

namespace FinTrack.E2E.Tests;

/// <summary>The figures of the scenario on the days of a month before its first business day. Fast.</summary>
public sealed partial class HarnessTests
{
    [Theory]
    [InlineData("2027-05-01", "15 701,00 PLN", "16 701,00 PLN")] // A Saturday: April's rate, 4.2000.
    [InlineData("2027-05-02", "15 701,00 PLN", "16 701,00 PLN")]
    [InlineData("2027-05-03", "15 650,50 PLN", "16 650,50 PLN")] // The first business day.
    public void TheScenariosConvertedFigures_FollowTheNewestRate(string today, string netWorth, string total)
    {
        var rates = new ScenarioRates(new SuiteRates(Date(today)));

        (rates.CurrentNetWorth, rates.OverviewTotal).ShouldBe((netWorth, total));
    }

    [Theory]
    [InlineData("2027-05-01")]
    [InlineData("2027-05-02")]
    public void TheOfflinePart_IsRefusedBeforeMsFirstBusinessDay(string today) =>
        Should.Throw<InvalidOperationException>(() => new ScenarioRates(new SuiteRates(Date(today))).RequireARateOfMForOffline(new ScenarioMonths(Date(today))))
            .Message.ShouldContain("no business day yet");

    [Theory]
    [InlineData("2027-05-03")]
    [InlineData("2027-01-01")]
    public void TheOfflinePart_RunsFromMsFirstBusinessDay(string today) =>
        Should.NotThrow(() => new ScenarioRates(new SuiteRates(Date(today))).RequireARateOfMForOffline(new ScenarioMonths(Date(today))));
}
