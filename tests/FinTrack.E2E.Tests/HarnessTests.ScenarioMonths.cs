using System.Globalization;
using FinTrack.E2E.Tests.Harness;
using FinTrack.E2E.Tests.Scenario;

namespace FinTrack.E2E.Tests;

/// <summary>The dates of the phase 2 scenario. Fast, and part of this class so that <c>run-e2e.ps1</c> leaves them out.</summary>
public sealed partial class HarnessTests
{
    [Theory]
    [InlineData("2026-12-28", "December 2026", "November 2026", "October 2026")]
    [InlineData("2027-01-15", "January 2027", "December 2026", "November 2026")]
    [InlineData("2027-02-01", "February 2027", "January 2027", "December 2026")]
    [InlineData("2028-03-31", "March 2028", "February 2028", "January 2028")]
    public void TheScenariosMonths_AreTheRunsAndTheTwoBefore(string today, string m, string m1, string m2)
    {
        var months = new ScenarioMonths(Date(today));

        (months.M.Name, months.M1.Name, months.M2.Name).ShouldBe((m, m1, m2));
    }

    [Fact]
    public void TheDaysOfAMonth_EndWhereTheCalendarDoes()
    {
        var months = new ScenarioMonths(Date("2028-04-02"));

        months.M2.First.ShouldBe(Date("2028-02-01"));
        months.M2.Last.ShouldBe(Date("2028-02-29"));
        months.M1.Day(10).ShouldBe(Date("2028-03-10"));
        ScenarioMonths.Text(months.M.First).ShouldBe("01.04.2028");
    }

    // PLN is 4.1000 in the month of the run and 4.2000 in the one before (SuiteRates).
    [Theory]
    [InlineData("2027-05-01", "4.2000")] // A Saturday: the newest rate is Friday's, of April.
    [InlineData("2027-05-02", "4.2000")] // A Sunday.
    [InlineData("2027-05-03", "4.1000")] // The first business day of May.
    [InlineData("2027-01-01", "4.1000")] // A Friday: a business day for the stub.
    [InlineData("2028-01-02", "4.2000")] // A Sunday: Friday is 31 December, of the year before.
    public void BeforeTheFirstBusinessDayOfM_MsRateIsStillTheMonthBefores(string today, string expected)
    {
        var rates = new SuiteRates(Date(today));

        rates.RateOn("PLN", new ScenarioMonths(rates.Today).Today).ShouldBe(decimal.Parse(expected, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("2026-12-28T22:59:59Z")]
    [InlineData("2026-12-27T23:00:00Z")] // Midnight in Warsaw in winter: the run's day begins.
    public void ARunOnOneDayInWarsaw_GoesOn(string now) =>
        Should.NotThrow(() => new ScenarioMonths(Date("2026-12-28")).RequireSameDay(Instant(now)));

    [Fact]
    public void ARunThatCrossesMidnightInWarsaw_IsRefusedWithThatReason() =>
        Should.Throw<InvalidOperationException>(() => new ScenarioMonths(Date("2026-12-28")).RequireSameDay(Instant("2026-12-28T23:00:00Z")))
            .Message.ShouldContain("crossed midnight");

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateTimeOffset Instant(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
}
