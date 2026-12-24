using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>
/// The owner's net worth at the end of every month of a range, per currency and converted to the reporting currency
/// (plan 2 step 23, C5, C6). Read only. <c>GET /api/v1/reports/net-worth[?from=yyyy-MM&amp;to=yyyy-MM]</c>.
/// </summary>
/// <remarks>
/// <para>
/// The range has both ends included. <paramref name="To"/> defaults to the current month in the owner's time zone and
/// <paramref name="From"/> to eleven months before <c>to</c> (twelve points), never before <c>0001-01</c>.
/// </para>
/// <para>
/// Fails with <c>NotFound</c> <c>settings.not_found</c> before the owner's settings are saved; then, checked in this order: with
/// <c>BusinessRule</c> <c>report.month_in_future</c> when either month is after the current one; with <c>validation.failed</c>
/// (rule <c>MonthOrder</c>, field <c>from</c>) when <c>from</c> is after <c>to</c>; with <c>validation.failed</c> (rule
/// <c>RangeTooLong</c>, field <c>from</c>) when the range has more than 120 months.
/// </para>
/// </remarks>
/// <param name="From">The first month of the range (<c>yyyy-MM</c>), or <c>null</c> for the default.</param>
/// <param name="To">The last month of the range (<c>yyyy-MM</c>), or <c>null</c> for the current month.</param>
public sealed record GetNetWorthHistory(YearMonth? From = null, YearMonth? To = null) : IQuery<Result<NetWorthHistoryDto>>;
