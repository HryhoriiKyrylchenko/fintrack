using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>
/// The owner's month in figures, per currency: what came in, what went out, what moved between buckets, the loans, the plans and the net
/// worth at the start and the end of the month (ARCHITECTURE 4.2 to 4.5, plan 2 C7). Read only. <c>GET /api/v1/reports/monthly[?month=yyyy-MM]</c>.
/// </summary>
/// <remarks>
/// <para>
/// The report is "as known today" (plan 2 C6): it is computed from the journal as it stands now, so an entry dated in the month but written
/// later counts, and an entry reversed later counts as if it never happened, whatever the reversal's own date. Plans are shown by today's
/// definitions (see <see cref="MonthlyPlanDto"/>). <see cref="MonthlyReportDto.KnownOn"/> says which day "today" was.
/// </para>
/// <para>
/// Fails with <c>NotFound</c> <c>settings.not_found</c> before the owner's settings are saved (today is needed), and with
/// <c>BusinessRule</c> <c>report.month_in_future</c> (422) when <paramref name="Month"/> is after the current month in the owner's time zone;
/// it is never clamped. The first month, <c>0001-01</c>, has no previous month end to start from and is refused with
/// <c>validation.failed</c> (rule <c>MonthRange</c>, field <c>month</c>). A month before the owner's first entry is an ordinary answer
/// without currency sections.
/// </para>
/// </remarks>
/// <param name="Month">
/// The month to report (<c>yyyy-MM</c>), not after the current month in the owner's time zone; <c>null</c> means the current month in the
/// owner's time zone.
/// </param>
public sealed record GetMonthlyReport(YearMonth? Month = null) : IQuery<Result<MonthlyReportDto>>;
