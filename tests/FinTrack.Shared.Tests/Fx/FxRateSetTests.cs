using FinTrack.Shared.Infrastructure.Fx;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Shared.Tests.Fx;

/// <summary>
/// What a rate set says about a currency, and how a later answer fills it (plan 2 C28): a stored rate is final, and a
/// code is never both published and not published.
/// </summary>
public class FxRateSetTests
{
    private static readonly DateOnly Friday = new(2026, 1, 16);
    private static readonly DateTimeOffset Stored = new(2026, 1, 16, 17, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ASet_KnowsItsBase_ItsRates_AndWhatWasNotPublished_ButNothingElse()
    {
        var set = Set(Stored, [("PLN", 4.2m)], "USD");

        set.Knows(Currency.Eur).ShouldBeTrue();
        set.Knows(Currency.Pln).ShouldBeTrue();
        set.Knows(Currency.Usd).ShouldBeTrue();
        set.Knows(Currency.Cny).ShouldBeFalse();
    }

    [Fact]
    public void AFilledSet_KeepsItsRatesIdAndFetchTime_AndGainsTheRest()
    {
        var stored = Set(Stored, [("PLN", 4.2m)], "CNY", "USD");
        var fetched = Set(Stored.AddDays(3), [("CZK", 25m), ("PLN", 9m), ("USD", 1.1m)], "CNY", "HUF");

        var filled = stored.FilledWith(fetched);

        filled.Id.ShouldBe(stored.Id);
        filled.FetchedAt.ShouldBe(Stored);
        filled.Rates.ShouldBe(new Dictionary<string, decimal> { ["CZK"] = 25m, ["PLN"] = 4.2m, ["USD"] = 1.1m }, ignoreOrder: true);
        filled.NotPublished.ShouldBe(["CNY", "HUF"]);
    }

    [Fact]
    public void ARateLeftOutOfALaterAnswer_StaysAsItIs()
    {
        var stored = Set(Stored, [("PLN", 4.2m), ("USD", 1.1m)]);

        var filled = stored.FilledWith(Set(Stored.AddDays(3), [("PLN", 4.2m)], "USD"));

        filled.Rates["USD"].ShouldBe(1.1m);
        filled.NotPublished.ShouldBeEmpty();
    }

    private static FxRateSet Set(DateTimeOffset fetchedAt, (string Code, decimal Rate)[] rates, params string[] notPublished) =>
        new(Guid.CreateVersion7(fetchedAt), FxRateSet.CurrentSchemaVersion, Currency.Eur, Friday, rates.ToDictionary(pair => pair.Code, pair => pair.Rate), fetchedAt) { NotPublished = notPublished };
}
