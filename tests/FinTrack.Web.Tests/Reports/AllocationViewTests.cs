using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Overview;
using FinTrack.Web.Reports;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;
using static FinTrack.Web.Tests.Reports.ReportTestSupport;

namespace FinTrack.Web.Tests.Reports;

/// <summary>The allocation as the donut, table and CSV show it (plan 2 step 24). Every figure is invented.</summary>
public class AllocationViewTests
{
    private static AllocationShareDto Share(string? name, decimal amount, decimal? share, ConversionDto? conversion = null, Currency? currency = null, Guid? id = null) =>
        new(
            id ?? Guid.CreateVersion7(),
            name,
            BucketKind.Savings,
            name is null ? BucketSystemRole.Unallocated : BucketSystemRole.None,
            Money.From(amount, currency ?? Currency.Pln),
            conversion,
            share);

    private static AllocationView View(params AllocationShareDto[] buckets) => new(
        new AllocationSharesDto(KnownOn, Currency.Pln, Converted(1000m, null), buckets));

    private static AllocationShareDto[] Users(int count) =>
        [.. Enumerable.Range(1, count).Select(number => Share($"Bucket {number}", 10m * number, 0.1m))];

    [Theory]
    [InlineData(7, "Unallocated", 8)]
    [InlineData(8, "Other", 8)]
    [InlineData(9, "Other", 8)]
    public void ThereAreNeverMoreThanEightSlices_AndTheLastOneIsGrey(int users, string last, int slices)
    {
        var view = View([.. Users(users), Share(null, 5m, 0.01m)]);

        var drawn = view.Slices(L);

        drawn.Count.ShouldBe(slices);
        drawn[^1].Name.ShouldBe(last);
        drawn[^1].Colour.ShouldBe("#999999");
        drawn.Take(7).Select(slice => slice.Name).ShouldBe(Enumerable.Range(1, 7).Select(number => $"Bucket {number}"));
    }

    [Fact]
    public void WithNothingFromTheEighthOn_ThereIsNoOther()
    {
        var view = View([.. Users(7), Share("Eighth", 0m, 0m), Share(null, 0m, 0m)]);

        view.Slices(L).Select(slice => slice.Name).ShouldBe(Enumerable.Range(1, 7).Select(number => $"Bucket {number}"));
    }

    [Fact]
    public void ThePercent_FollowsTheOwnersLocale() =>
        AllocationView.Percent(0.123456m, System.Globalization.CultureInfo.GetCultureInfo("pl-PL")).ShouldBe("12,3%");

    [Fact]
    public void Other_SumsTheEighthOn_WithUnallocated_InDecimals()
    {
        var view = View([.. Users(9), Share(null, 0.10m, 0.000001m), Share(null, 0.20m, 0.000002m, new ConversionDto(Pln(0.85m), 4.25m, KnownOn), Currency.Eur)]);

        var other = view.Slices(L)[^1];

        other.Amount.ShouldBe(Pln(80m + 90m + 0.10m + 0.85m));
        other.Share.ShouldBe(0.200003m);
    }

    [Fact]
    public void SeveralUnallocatedBuckets_AreOneSlice_AndTheTableListsEach()
    {
        var view = View(
            Share(null, 30m, 0.3m),
            Share("Car", 50m, 0.5m),
            Share(null, 4m, 0.2m, new ConversionDto(Pln(20m), 5m, KnownOn), Currency.Eur));

        var slices = view.Slices(L);

        slices.Select(slice => (slice.Name, slice.Amount, slice.Share)).ShouldBe([("Car", Pln(50m), 0.5m), ("Unallocated", Pln(50m), 0.5m)]);
        view.Rows(L).Select(row => row.Name).ShouldBe(["Unallocated (PLN)", "Car", "Unallocated (EUR)"]);
    }

    [Fact]
    public void AnUnallocatedInTheMiddle_ShiftsNoColour()
    {
        var view = View(Share("Car", 10m, 0.4m), Share(null, 5m, 0.2m), Share("Trip", 10m, 0.4m));

        view.Slices(L).Select(slice => (slice.Name, slice.Colour)).ShouldBe([("Car", "#0072B2"), ("Trip", "#E69F00"), ("Unallocated", "#999999")]);
        view.Rows(L).Select(row => row.Colour).ShouldBe(["#0072B2", "#999999", "#E69F00"]);
    }

    [Fact]
    public void ZeroAndNegativeBuckets_AreNotDrawn_KeepTheirColourPlace_AndNegativeOnesAreNamed()
    {
        var view = View(Share("Empty", 0m, 0m), Share("Coins", -3m, null), Share("Car", 10m, 1m));

        var slice = view.Slices(L).ShouldHaveSingleItem();
        slice.Name.ShouldBe("Car");
        slice.Colour.ShouldBe("#009E73");
        view.Negative(L).ShouldBe(["Coins"]);
        view.Rows(L).Count.ShouldBe(3);
        view.IsEmpty.ShouldBeFalse();
    }

    [Fact]
    public void WithOnlyZeros_ThereIsNothing()
    {
        var view = View(Share("Car", 0m, null), Share(null, 0m, null));

        view.IsEmpty.ShouldBeTrue();
        view.Slices(L).ShouldBeEmpty();
    }

    [Fact]
    public void WithoutARate_ThereAreNoSlicesOrConvertedFigures_ButTheOwnAmountsStay()
    {
        var view = new AllocationView(new AllocationSharesDto(
            KnownOn, Currency.Pln, Gap(), [Share("Car", 10m, null), Share("Trip", 7m, null, currency: Currency.Eur)]));

        view.IsRateMissing.ShouldBeTrue();
        view.IsEmpty.ShouldBeFalse();
        view.Slices(L).ShouldBeEmpty();
        view.Rows(L).Select(row => (row.Own, row.Converted, row.Share)).ShouldBe([(Pln(10m), null, null), (Eur(7m), null, null)]);
        AllocationCsv.Rows(view, L, new CsvWriter(English))[^2][^1].ShouldStartWith("An exchange rate is missing");
    }

    [Fact]
    public void TheTooltip_HasTheNameTheExactAmountAndTheShareInPercent() =>
        View(Share("Car", 1234.56m, 0.123456m)).Tooltips(L, English).ShouldBe(["Car | PLN\u00a01,234.56 | 12.3%"]);

    // A share comes from the unrounded value: 1 JPY can be 0.00 PLN by itself and still half of a total of 0.01.
    [Fact]
    public void TheDonut_IsDrawnFromTheShares_SoHoldingsThatConvertToZeroStillShow()
    {
        var conversion = new ConversionDto(Pln(0m), 0.004m, KnownOn);
        var view = new AllocationView(new AllocationSharesDto(
            KnownOn,
            Currency.Pln,
            Converted(0.01m, KnownOn),
            [Share("Car", 1m, 0.5m, conversion, Currency.Jpy), Share("Trip", 1m, 0.5m, conversion, Currency.Jpy)]));

        view.DrawnValues(L).ShouldBe([0.5, 0.5]);
        view.Slices(L).Select(slice => slice.Amount).ShouldBe([Pln(0m), Pln(0m)]);
    }

    [Theory]
    [InlineData("pl-PL", "Trip;2026-11-29;4,00;EUR;20,00;PLN;2026-11-27;0,200000;\r\n")]
    [InlineData("en-US", "Trip,2026-11-29,4.00,EUR,20.00,PLN,2026-11-27,0.200000,\r\n")]
    public void TheCsv_FollowsTheOwnersSeparators(string culture, string line)
    {
        var view = View(Share("Trip", 4m, 0.200000m, new ConversionDto(Pln(20m), 5m, new DateOnly(2026, 11, 27)), Currency.Eur));
        var writer = new CsvWriter(System.Globalization.CultureInfo.GetCultureInfo(culture));

        writer.Text(AllocationCsv.Rows(view, L, writer)).ShouldContain(line);
        AllocationCsv.FileName(view).ShouldBe("fintrack-allocation-2026-11-29.csv");
    }

    [Fact]
    public void ABucket_HasTheSameColour_InTheAllocation_TheHistoryChoice_AndOnTheOverview()
    {
        static BucketDto Definition(string? name, BucketStatus status = BucketStatus.Active) =>
            new(Guid.CreateVersion7(), name, Currency.Pln, BucketKind.Savings, null, status, name is null ? BucketSystemRole.Unallocated : BucketSystemRole.None);

        var unallocated = Definition(null);
        var car = Definition("Car");
        var old = Definition("Old", BucketStatus.Archived);
        var trip = Definition("Trip");
        BucketDto[] all = [unallocated, car, old, trip];
        var active = all.Where(bucket => bucket.Status == BucketStatus.Active).ToArray();

        var allocation = View([.. active.Select(bucket => Share(bucket.Name, 10m, 0.3m, id: bucket.Id))]);
        var history = BucketChoices.From(all).Colours;
        var overview = OverviewView.From(new BudgetOverviewDto(
            Currency.Pln,
            KnownOn,
            [],
            new ReportingTotalDto(Pln(30m), null, null),
            [
                .. active.Select(bucket => new BucketSummaryDto(
                    bucket.Id, bucket.Name, bucket.Currency, bucket.Kind, null, bucket.SystemRole, Pln(10m), Pln(10m), Pln(0m))
                {
                    DueByPlans = Pln(0m),
                    Shortfall = Pln(0m),
                }),
            ]));

        foreach (var (bucket, colour) in new[] { (unallocated, "#999999"), (car, "#0072B2"), (trip, "#E69F00") })
        {
            allocation.Rows(L)[Array.IndexOf(active, bucket)].Colour.ShouldBe(colour);
            history.Of(bucket.Id).ShouldBe(colour);
            overview.Cards.Single(card => card.Bucket.Id == bucket.Id).Colour.ShouldBe(colour);
        }

        history.Of(old.Id).ShouldBe("#999999");
    }
}
