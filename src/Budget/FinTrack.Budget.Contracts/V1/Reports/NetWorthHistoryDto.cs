using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>The answer to <see cref="GetNetWorthHistory"/>, version 1 of the contract. It is "as known today" (plan 2 C6).</summary>
/// <remarks>
/// Net worth of a currency at a point is the sum of <c>Available</c> over every bucket of that currency then, as in
/// <see cref="MonthlyReportDto"/>.
/// </remarks>
/// <param name="KnownOn">Today in the owner's time zone: the day "as known today" refers to.</param>
/// <param name="From">The first month of the range, as resolved (the default filled in).</param>
/// <param name="To">The last month of the range, as resolved.</param>
/// <param name="ReportingCurrency">The owner's reporting currency (a setting). JSON: its code.</param>
/// <param name="Currencies">
/// Every currency with a non-zero net worth at any point of the range: the reporting currency first (when it has one), then the
/// others by code. Every point lists all of them in this order. JSON: their codes.
/// </param>
/// <param name="Points">One point per month of the range, oldest first, months before the first entry included.</param>
/// <param name="FirstEntryMonth">
/// The month of the owner's first effective entry that moves money (opening balance, deposit, spend, adjustment, transfer, borrow or
/// repayment), over the whole journal and not only the range; <c>null</c> when there is none.
/// </param>
public sealed record NetWorthHistoryDto(
    DateOnly KnownOn,
    YearMonth From,
    YearMonth To,
    Currency ReportingCurrency,
    IReadOnlyList<Currency> Currencies,
    IReadOnlyList<NetWorthPointDto> Points,
    YearMonth? FirstEntryMonth);

/// <summary>Net worth at the end of one month.</summary>
/// <param name="Month">The month.</param>
/// <param name="Day">The day of the figures and of the rate: the month's last day, or today for the current month.</param>
/// <param name="Currencies">One amount per currency of <see cref="NetWorthHistoryDto.Currencies"/>, in that order, zero included.</param>
/// <param name="Reporting">
/// The point's net worth in the reporting currency, all or nothing, with the rate date or the reason (<see cref="ConvertedTotalDto"/>).
/// The current month follows the same rule: without a rate for today it is a gap, although the overview then shows its total at the
/// newest stored rate.
/// </param>
public sealed record NetWorthPointDto(
    YearMonth Month,
    DateOnly Day,
    IReadOnlyList<NetWorthAmountDto> Currencies,
    ConvertedTotalDto Reporting);

/// <summary>One currency's net worth at a point.</summary>
/// <param name="Amount">The net worth, in its own currency.</param>
/// <param name="Conversion">
/// <paramref name="Amount"/> converted to the reporting currency at the rate of the point's day; <c>null</c> for the reporting currency
/// itself, when the amount is zero, and when the point could not be converted (see <see cref="NetWorthPointDto.Reporting"/>).
/// </param>
public sealed record NetWorthAmountDto(Money Amount, ConversionDto? Conversion);
