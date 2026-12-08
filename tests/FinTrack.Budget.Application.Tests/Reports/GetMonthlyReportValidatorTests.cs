using FinTrack.Budget.Application.Reports;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Application.Tests.Reports;

/// <summary>The shape of a <c>GetMonthlyReport</c> query: the first month has no month end before it to start from.</summary>
public class GetMonthlyReportValidatorTests
{
    private readonly GetMonthlyReportValidator validator = new();

    [Fact]
    public void NoMonth_IsValid() => validator.Validate(new GetMonthlyReport()).IsValid.ShouldBeTrue();

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2026, 12)]
    [InlineData(9999, 12)]
    public void AnyOtherMonth_IsValid(int year, int month) =>
        validator.Validate(new GetMonthlyReport(new YearMonth(year, month))).IsValid.ShouldBeTrue();

    [Fact]
    public void TheFirstMonth_IsInvalid_AtMonth_WithTheMonthRangeRule()
    {
        var failure = validator.Validate(new GetMonthlyReport(YearMonth.MinValue)).Errors.ShouldHaveSingleItem();

        failure.PropertyName.ShouldBe("Month");
        failure.ErrorCode.ShouldBe(GetMonthlyReportValidator.MonthRange);
    }
}
