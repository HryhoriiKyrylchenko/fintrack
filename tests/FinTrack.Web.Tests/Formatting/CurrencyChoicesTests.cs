using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Formatting;
using FinTrack.Web.Tests.Plans;

namespace FinTrack.Web.Tests.Formatting;

/// <summary>The one ordered list of currencies every screen offers (plan 2 C28).</summary>
public class CurrencyChoicesTests
{
    [Fact]
    public void TheList_HoldsEveryRegisteredCurrencyOnce()
    {
        CurrencyChoices.All.ShouldBe(Currency.All, ignoreOrder: true);
        CurrencyChoices.All.Distinct().Count().ShouldBe(CurrencyChoices.All.Count);
    }

    [Fact]
    public void TheList_StartsWithPlnEurUsd_ThenGoesByCode() =>
        CurrencyChoices.All.Select(currency => currency.Code).ShouldBe(
            ["PLN", "EUR", "USD", "AUD", "CAD", "CHF", "CNY", "CZK", "DKK", "GBP", "HUF", "JPY", "NOK", "RON", "SEK"]);

    [Fact]
    public void EveryCurrency_HasItsName_WithItsCode()
    {
        foreach (var currency in CurrencyChoices.All)
        {
            var name = PlanTestSupport.L["Currency." + currency.Code];

            name.ResourceNotFound.ShouldBeFalse(currency.Code);
            name.Value.ShouldEndWith($"({currency.Code})");
        }
    }
}
