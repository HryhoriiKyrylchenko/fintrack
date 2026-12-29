using FinTrack.E2E.Tests.Harness;

namespace FinTrack.E2E.Tests.Scenario;

/// <summary>
/// The converted figures that depend on M's rate, as literals. PLN is 4.1000 per EUR in M and 4.2000 in M-1 (<see cref="SuiteRates"/>).
/// Before M's first business day the newest rate is still M-1's (step 32c, "Figures"), so the first literal of each pair holds then.
/// </summary>
public sealed class ScenarioRates(SuiteRates rates)
{
    private readonly bool beforeMsFirstBusinessDay = rates.RateOn("PLN", rates.Today) == 4.2000m;

    /// <summary>The day of the newest rate: the rate date of every conversion of today.</summary>
    public DateOnly CurrentRateDay => SuiteRates.RateDay(rates.Today);

    /// <summary>Row 12: M's converted point, 13 580,00 PLN and 505,00 EUR.</summary>
    public string CurrentNetWorth => beforeMsFirstBusinessDay ? "15 701,00 PLN" : "15 650,50 PLN";

    /// <summary>The Overview's converted total after row 21, 14 580,00 PLN and 505,00 EUR.</summary>
    public string OverviewTotal => beforeMsFirstBusinessDay ? "16 701,00 PLN" : "16 650,50 PLN";

    /// <summary>Row 15: Holiday's 500,00 EUR and Unallocated's 5,00 EUR in PLN.</summary>
    public (string Holiday, string Unallocated) AllocationConverted =>
        beforeMsFirstBusinessDay ? ("2 100,00 PLN", "21,00 PLN") : ("2 050,00 PLN", "20,50 PLN");

    /// <summary>Row 15: the shares of Cushion, Car, Holiday and Unallocated (EUR), in percent with one decimal.</summary>
    public (string Cushion, string Car, string Holiday, string Unallocated) AllocationShares =>
        beforeMsFirstBusinessDay ? ("68,7", "17,8", "13,4", "0,1") : ("68,9", "17,9", "13,1", "0,1");

    /// <summary>
    /// The offline part makes M-1's end a gap by deleting the rates of M-1's end and the seven days before it, the most an earlier rate may bridge.
    /// Before M's first business day the newest rate is one of them, so the part cannot be run that day.
    /// </summary>
    public void RequireARateOfMForOffline(ScenarioMonths months)
    {
        ArgumentNullException.ThrowIfNull(months);
        if (CurrentRateDay <= months.M1.Last)
        {
            throw new InvalidOperationException(
                $"The offline part cannot run on {ScenarioMonths.Text(months.Today)}: {months.M.Name} has no business day yet, so the newest rate is also the one of the end of {months.M1.Name}, which this part deletes. Every earlier row passed; run it again from the first business day.");
        }
    }
}
