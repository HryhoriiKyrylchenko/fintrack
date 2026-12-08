using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Shared.Tests.Monetary;

/// <summary>The rates in force on one asked date (plan 2 C5): crossed through the reference currency, dated by their rate date.</summary>
public class FxRatesOnTests
{
    private static readonly DateOnly MonthEnd = new(2025, 11, 30);
    private static readonly DateOnly Friday = new(2025, 11, 28);

    private static FxRatesOn Rates() =>
        new(MonthEnd, Friday, new Dictionary<Currency, decimal> { [Currency.Eur] = 1m, [Currency.Pln] = 4.2135m, [Currency.Usd] = 1.0912m });

    [Fact]
    public void ARate_IsTheUnroundedQuotient_DatedByTheRateDate()
    {
        var rates = Rates();

        rates.Rate(Currency.Pln, Currency.Usd).ShouldBe(new FxRate(Currency.Pln, Currency.Usd, 1.0912m / 4.2135m, Friday));
        rates.Rate(Currency.Usd, Currency.Pln).ShouldBe(new FxRate(Currency.Usd, Currency.Pln, 4.2135m / 1.0912m, Friday));
        rates.Rate(Currency.Eur, Currency.Pln).Rate.ShouldBe(4.2135m);
        rates.Rate(Currency.Pln, Currency.Eur).Rate.ShouldBe(1m / 4.2135m);
    }

    [Fact]
    public void TheSameCurrency_IsOne()
    {
        var rate = Rates().Rate(Currency.Pln, Currency.Pln);

        rate.Rate.ShouldBe(1m);
        rate.Date.ShouldBe(Friday);
    }

    [Fact]
    public void TheAskedDate_AndTheRateDate_AreKeptApart()
    {
        var rates = Rates();

        rates.Date.ShouldBe(MonthEnd);
        rates.RateDate.ShouldBe(Friday);
        rates.Currencies.ShouldBe([Currency.Eur, Currency.Pln, Currency.Usd], ignoreOrder: true);
    }

    [Fact]
    public void ACurrencyThatWasNotAsked_IsABug()
    {
        var rates = new FxRatesOn(MonthEnd, Friday, new Dictionary<Currency, decimal> { [Currency.Eur] = 1m, [Currency.Pln] = 4.2135m });

        Should.Throw<ArgumentException>(() => rates.Rate(Currency.Pln, Currency.Usd));
        Should.Throw<ArgumentException>(() => rates.Rate(Currency.Usd, Currency.Pln));
        Should.Throw<ArgumentException>(() => rates.Rate(Currency.Usd, Currency.Usd));
    }

    [Fact]
    public void ALaterRateDate_CannotStandInForAnEarlierDay() =>
        Should.Throw<ArgumentOutOfRangeException>(() => new FxRatesOn(Friday, MonthEnd, new Dictionary<Currency, decimal> { [Currency.Pln] = 4m }));

    [Theory]
    [InlineData("0")]
    [InlineData("-4.2")]
    public void ARate_IsAboveZero(string units) =>
        Should.Throw<ArgumentOutOfRangeException>(() => new FxRatesOn(MonthEnd, Friday, new Dictionary<Currency, decimal>
        {
            [Currency.Pln] = decimal.Parse(units, System.Globalization.CultureInfo.InvariantCulture),
        }));

    [Fact]
    public void TheRates_AreCopied()
    {
        var units = new Dictionary<Currency, decimal> { [Currency.Eur] = 1m, [Currency.Pln] = 4.2m };
        var rates = new FxRatesOn(MonthEnd, Friday, units);

        units[Currency.Pln] = 9m;

        rates.Rate(Currency.Eur, Currency.Pln).Rate.ShouldBe(4.2m);
    }
}
