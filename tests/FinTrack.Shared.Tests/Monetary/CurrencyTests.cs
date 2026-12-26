using System.Reflection;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;

namespace FinTrack.Shared.Tests.Monetary;

public class CurrencyTests
{
    /// <summary>
    /// Every currency with its decimals. A line is only ever added: stored entries are read strictly, so a code that is
    /// removed, or whose decimals change, makes stored data unreadable (plan 2 C28).
    /// </summary>
    public static TheoryData<string, int> Registered => new()
    {
        { "AUD", 2 },
        { "CAD", 2 },
        { "CHF", 2 },
        { "CNY", 2 },
        { "CZK", 2 },
        { "DKK", 2 },
        { "EUR", 2 },
        { "GBP", 2 },
        { "HUF", 2 },
        { "JPY", 0 },
        { "NOK", 2 },
        { "PLN", 2 },
        { "RON", 2 },
        { "SEK", 2 },
        { "USD", 2 },
    };

    [Fact]
    public void All_IsExactlyThePinnedList_ACodeIsNeverRemoved() =>
        Currency.All.Select(currency => (currency.Code, currency.DecimalPlaces))
            .ShouldBe(Registered.Select(row => row.Data), ignoreOrder: true);

    [Fact]
    public void EveryCurrencyField_IsNamedByItsCode_AndRegistered()
    {
        var fields = typeof(Currency).GetFields(BindingFlags.Public | BindingFlags.Static).Where(field => field.FieldType == typeof(Currency)).ToList();

        fields.Count.ShouldBe(Currency.All.Count);
        foreach (var field in fields)
        {
            Currency.FromCode(field.Name.ToUpperInvariant()).Value.ShouldBeSameAs(field.GetValue(null));
        }
    }

    [Theory]
    [MemberData(nameof(Registered))]
    public void FromCode_RegisteredCurrency_ReturnsIt(string code, int decimalPlaces)
    {
        var result = Currency.FromCode(code);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Code.ShouldBe(code);
        result.Value.DecimalPlaces.ShouldBe(decimalPlaces);
    }

    [Fact]
    public void FromCode_ReturnsTheSameInstanceAsTheStaticField() =>
        Currency.FromCode("PLN").Value.ShouldBeSameAs(Currency.Pln);

    [Theory]
    [InlineData("XYZ")]
    [InlineData("pln")]
    [InlineData(" PLN")]
    [InlineData("")]
    public void FromCode_UnknownCode_Fails(string code)
    {
        var result = Currency.FromCode(code);

        result.ShouldFailWith(ErrorCodes.CurrencyUnknown, ErrorKind.Validation)
            .Parameters.ShouldBe(new Dictionary<string, object> { ["currency"] = code });
    }

    [Fact]
    public void FromCode_Null_Fails() =>
        Currency.FromCode(null).ShouldFailWith(ErrorCodes.CurrencyUnknown, ErrorKind.Validation)
            .Parameters.ShouldBeEmpty();

    [Fact]
    public void Equality_IsByCodeAndPrecision()
    {
        Currency.Pln.ShouldBe(Currency.FromCode("PLN").Value);
        Currency.Pln.ShouldNotBe(Currency.Eur);
    }

    [Fact]
    public void ToString_IsTheCode() => Currency.Usd.ToString().ShouldBe("USD");

    [Theory]
    [InlineData("A1", 0)]
    [InlineData("USDT", 6)]
    [InlineData("ETH", 18)]
    [InlineData("ABCDEFGHIJ", 2)] // the longest code allowed
    public void Define_ValidDefinition_Works(string code, int decimalPlaces) =>
        Currency.Define(code, decimalPlaces).DecimalPlaces.ShouldBe(decimalPlaces);

    [Theory]
    [InlineData("P", 2)]
    [InlineData("pln", 2)]
    [InlineData("PL N", 2)]
    [InlineData("ABCDEFGHIJK", 2)]
    [InlineData("PLN", -1)]
    [InlineData("PLN", 19)]
    public void Define_InvalidDefinition_Throws(string code, int decimalPlaces) =>
        Should.Throw<ArgumentException>(() => Currency.Define(code, decimalPlaces));
}
