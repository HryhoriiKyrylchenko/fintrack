using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;

namespace FinTrack.Budget.Infrastructure.IntegrationTests;

/// <summary>The fixed rates answer past days as the integration tests need: EUR and PLN on every date, any other currency as a gap.</summary>
public class FixedFxRatesTests
{
    private static readonly DateOnly Sunday = new(2026, 3, 1);

    [Fact]
    public async Task EurAndPln_AreAnsweredOnEveryDate_WithTheDateAsRateDate()
    {
        var answer = await FixedFxRates.Instance.GetRatesOnAsync([Sunday, Sunday.AddDays(1)], [Currency.Pln, Currency.Eur], TestContext.Current.CancellationToken);

        answer.Keys.ShouldBe([Sunday, Sunday.AddDays(1)], ignoreOrder: true);
        answer.Values.ShouldAllBe(rates => rates.IsSuccess);
        answer[Sunday].Value.RateDate.ShouldBe(Sunday);
        answer[Sunday].Value.Rate(Currency.Eur, Currency.Pln).Rate.ShouldBe(FixedFxRates.EurToPln.Rate);
    }

    [Fact]
    public async Task AnyOtherCurrency_IsAGapOnEveryDate()
    {
        var answer = await FixedFxRates.Instance.GetRatesOnAsync([Sunday], [Currency.Pln, Currency.Usd], TestContext.Current.CancellationToken);

        answer[Sunday].IsFailed.ShouldBeTrue();
        answer[Sunday].Errors.ShouldHaveSingleItem().ShouldBeOfType<AppError>().Code.ShouldBe(ErrorCodes.FxRateUnavailable);
    }

    [Fact]
    public async Task OneCurrencyOnly_IsTheIdentity_AndNoDatesIsAnEmptyAnswer()
    {
        var identity = await FixedFxRates.Instance.GetRatesOnAsync([Sunday], [Currency.Usd], TestContext.Current.CancellationToken);
        var none = await FixedFxRates.Instance.GetRatesOnAsync([], [Currency.Pln, Currency.Eur], TestContext.Current.CancellationToken);

        identity[Sunday].Value.Rate(Currency.Usd, Currency.Usd).Rate.ShouldBe(1m);
        none.ShouldBeEmpty();
    }
}
