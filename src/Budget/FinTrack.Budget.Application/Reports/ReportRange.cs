using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;

namespace FinTrack.Budget.Application.Reports;

/// <summary>The months of a report over time, both ends included (plan 2 step 23).</summary>
internal sealed record ReportRange(YearMonth From, YearMonth To)
{
    /// <summary>The <c>rule</c> when <c>from</c> is after <c>to</c> (reported at <c>from</c>).</summary>
    public const string MonthOrder = "MonthOrder";

    /// <summary>The <c>rule</c> when the range has more than <see cref="MaxMonths"/> months (reported at <c>from</c>).</summary>
    public const string RangeTooLong = "RangeTooLong";

    /// <summary>The longest range: it bounds the replay points. The rates are one request, which runs from the earliest missing day to today.</summary>
    public const int MaxMonths = 120;

    private const int DefaultMonths = 12;

    /// <summary>Every month of the range, oldest first.</summary>
    public IReadOnlyList<YearMonth> Months =>
        [.. Enumerable.Range(0, YearMonth.MonthsBetween(From, To) + 1).Select(offset => From.AddMonths(offset))];

    /// <summary>
    /// Fills in the defaults (<paramref name="to"/>: <paramref name="current"/>; <paramref name="from"/>: eleven months before the last,
    /// not before 0001-01) and refuses, in this order, a month after the current one, a first month after the last and a range too long.
    /// </summary>
    public static Result<ReportRange> Resolve(YearMonth? from, YearMonth? to, YearMonth current)
    {
        if (from > current || to > current)
        {
            return Result.Fail<ReportRange>(AppError.BusinessRule(BudgetErrorCodes.ReportMonthInFuture));
        }

        var last = to ?? current;
        var first = from ?? last.AddMonths(-Math.Min(DefaultMonths - 1, YearMonth.MonthsBetween(YearMonth.MinValue, last)));
        if (first > last)
        {
            return Refused(MonthOrder);
        }

        if (YearMonth.MonthsBetween(first, last) + 1 > MaxMonths)
        {
            return Refused(RangeTooLong);
        }

        return Result.Ok(new ReportRange(first, last));
    }

    private static Result<ReportRange> Refused(string rule) =>
        Result.Fail<ReportRange>(AppError.Validation(ErrorCodes.ValidationFailed, ("field", "from"), ("rule", rule)));
}
