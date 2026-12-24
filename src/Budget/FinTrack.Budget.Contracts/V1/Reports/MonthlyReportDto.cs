using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>The answer to <see cref="GetMonthlyReport"/>, version 1 of the contract. Amounts of different currencies are never added, except in <see cref="Reporting"/>.</summary>
/// <remarks>
/// <para>
/// The report is "as known today": it comes from the journal as it stands on <paramref name="KnownOn"/>. An entry dated in the month but
/// written later counts; an entry reversed later (by a reversal dated on any day) counts as if it never happened; a reversal is never a line.
/// </para>
/// <para>
/// Net worth of a currency at a point in time is the sum of <c>Available</c> over every bucket of that currency at that point: savings buckets,
/// the <c>Unallocated</c> bucket, investment buckets at what was invested (net invested, not market value, so it may be negative) and archived
/// buckets that held money then. Money lent to the outside (a loan without a destination bucket) is not counted while it is outstanding.
/// </para>
/// </remarks>
/// <param name="Month">The month reported (<c>yyyy-MM</c>): the month asked for, or the current month in the owner's time zone.</param>
/// <param name="StartDay">The last day of the previous month: the day of <c>NetWorthStart</c> and of the start conversion's rate. The month's lines are the entries dated after it (from the first day of <paramref name="Month"/>) through <paramref name="EndDay"/>.</param>
/// <param name="EndDay">
/// The last day of the month, or <paramref name="KnownOn"/> for the current month (entries are never dated later, so the current month's end
/// is today so far). Net worth at the end is the net worth after the entries dated on or before this day.
/// </param>
/// <param name="KnownOn">Today in the owner's time zone: the day "as known today" refers to.</param>
/// <param name="ReportingCurrency">The owner's reporting currency (a setting); <paramref name="Reporting"/> is in it. JSON: its code.</param>
/// <param name="Currencies">
/// One section per currency that has a non-zero net worth at the start or the end of the month, or any non-zero line or plan figure in it: the
/// reporting currency first (when it has one), then the others by currency code. Empty, for example, for a month before the owner's first entry, and whenever everything is zero with no line.
/// </param>
/// <param name="Reporting">
/// Net worth at the start and at the end of the month in the reporting currency, each converted at its own day's rate (every foreign currency with a
/// non-zero net worth at that point, together with the reporting currency's own), or why it cannot be given. For this report a rate date is the
/// newest publication on or before the point's day; there is never a fallback to a later or to the newest stored rate.
/// </param>
public sealed record MonthlyReportDto(
    YearMonth Month,
    DateOnly StartDay,
    DateOnly EndDay,
    DateOnly KnownOn,
    Currency ReportingCurrency,
    IReadOnlyList<MonthlyCurrencySectionDto> Currencies,
    MonthlyReportingSummaryDto Reporting);

/// <summary>
/// One currency's month (<see cref="MonthlyReportDto.Currencies"/>). Every amount is in <paramref name="Currency"/> and zero (never missing)
/// when nothing of that kind happened. Lines read the effective entries (not reversed, never reversals) dated in the month (after
/// <see cref="MonthlyReportDto.StartDay"/>) through <see cref="MonthlyReportDto.EndDay"/>; entries that move no money (plan, pause, waiver,
/// limit and repayment-plan definitions) give no line.
/// </summary>
/// <remarks>
/// For every section, in its currency: <c>NetWorthChange = Income + OpeningBalances + TransfersIn - TransfersOut - Spends + AdjustmentsUp -
/// AdjustmentsDown - LoansOpenedToOutside + LoansRepaidFromOutside</c>. A loan opened into a bucket, and a repayment paid by a bucket, move
/// money between buckets and change no net worth; <see cref="LoansOpened"/> and <see cref="LoansRepaid"/> are shown whole nevertheless.
/// </remarks>
/// <param name="Currency">The currency. JSON: its code.</param>
/// <param name="NetWorthStart">The net worth on <see cref="MonthlyReportDto.StartDay"/>, the end of the previous month: the sum of <c>Available</c> of every bucket of this currency, see <see cref="MonthlyReportDto"/>.</param>
/// <param name="NetWorthEnd">The net worth at the end of the month (<see cref="MonthlyReportDto.EndDay"/>), same definition.</param>
/// <param name="NetWorthChange"><paramref name="NetWorthEnd"/> minus <paramref name="NetWorthStart"/>, in this currency.</param>
/// <param name="Income">The sum of deposits in the month, whether linked to a plan or not: the only income. Opening balances, adjustments, transfers and loans are never income.</param>
/// <param name="OpeningBalances">The sum of opening balances dated in the month: money that existed before the app and is never income.</param>
/// <param name="Spends">The sum of spends in the month.</param>
/// <param name="TransfersIn">The amounts that arrived in buckets of this currency through transfers (the transfer's received amount, in the destination's currency). A plan contribution made by a transfer is counted here, not as income.</param>
/// <param name="TransfersOut">The amounts that left buckets of this currency through transfers, fees included (the transfer's sent amount, in the source's currency). A transfer between two buckets of one currency appears in both lines.</param>
/// <param name="AdjustmentsUp">The sum of adjustments that increased a bucket (a correction, never income).</param>
/// <param name="AdjustmentsDown">The sum of adjustments that decreased a bucket, above zero.</param>
/// <param name="LoansOpened">The principal of every loan opened in the month (a borrow between buckets or to the outside), in the lender's currency.</param>
/// <param name="LoansOpenedToOutside">The part of <paramref name="LoansOpened"/> lent to the outside (no destination bucket): money that left the net worth.</param>
/// <param name="LoansRepaid">The sum of every repayment of a loan in the month (principal), from a bucket or from the outside, in the loan's currency.</param>
/// <param name="LoansRepaidFromOutside">The part of <paramref name="LoansRepaid"/> that came from the outside (no source bucket): money that returned to the net worth. Repayments are never income.</param>
/// <param name="Waived">The sum of the shortfalls of this currency's plans that were waived in the month (the effective part of each waiver, see <see cref="MonthlyPlanDto.Waived"/>). A waiver moves no money.</param>
/// <param name="StartConversion">
/// <paramref name="NetWorthStart"/> converted to the reporting currency at the rate of <see cref="MonthlyReportDto.StartDay"/>, with the rate used
/// and its date; <c>null</c> for the reporting currency itself, when the net worth is exactly zero (no rate was needed) and when no rate is known
/// for the day (see <see cref="MonthlyReportingSummaryDto.Start"/> for the reason).
/// </param>
/// <param name="EndConversion">Likewise for <paramref name="NetWorthEnd"/> at the rate of <see cref="MonthlyReportDto.EndDay"/> (today for the current month).</param>
/// <param name="Plans">
/// The contribution plans of this currency that cover the month, or have a non-zero figure in it, in the replay order of their creation: a plan
/// covers the month from its first month through its effective end (open without an end), paused and skipped months included. Empty without any.
/// </param>
public sealed record MonthlyCurrencySectionDto(
    Currency Currency,
    Money NetWorthStart,
    Money NetWorthEnd,
    Money NetWorthChange,
    Money Income,
    Money OpeningBalances,
    Money Spends,
    Money TransfersIn,
    Money TransfersOut,
    Money AdjustmentsUp,
    Money AdjustmentsDown,
    Money LoansOpened,
    Money LoansOpenedToOutside,
    Money LoansRepaid,
    Money LoansRepaidFromOutside,
    Money Waived,
    ConversionDto? StartConversion,
    ConversionDto? EndConversion,
    IReadOnlyList<MonthlyPlanDto> Plans);

/// <summary>
/// What one contribution plan did in the month, from today's definitions of the plan ("as known today": the plan's amounts, pauses, end and
/// limit cap as they stand now, and every contribution and waiver, applied to the month). Every amount is in the plan's currency.
/// </summary>
/// <param name="PlanId">The plan's ID (a GUID string in JSON).</param>
/// <param name="BucketId">The bucket the plan saves into (a GUID string in JSON).</param>
/// <param name="BucketName">The bucket's name today; plans are never on the <c>Unallocated</c> bucket, so a name is always set.</param>
/// <param name="Accrued">What the plan asked for in the month, after pauses and the bucket's limit cap; zero before its start, after its end and in paused months.</param>
/// <param name="Contributed">The deposits and transfers linked to the plan and dated in the month (a transfer counts the amount received).</param>
/// <param name="Waived">The effective part of the waivers dated in the month: at most what the months before it still lacked after the contributions and waivers before each one.</param>
/// <param name="ShortfallCarried">What the plan accrued through the end of the month, less the contributions dated through its end and the effective waivers through it, never below zero: the shortfall carried over into the next month. Never a loan.</param>
/// <param name="Paused">The mode of the pause that covers the month, or <c>null</c> when none does.</param>
public sealed record MonthlyPlanDto(
    Guid PlanId,
    Guid BucketId,
    string BucketName,
    Money Accrued,
    Money Contributed,
    Money Waived,
    Money ShortfallCarried,
    PauseMode? Paused);

/// <summary>The net worth of all currencies at the start and the end of the month in the reporting currency (<see cref="MonthlyReportDto.Reporting"/>).</summary>
/// <param name="Start">The net worth at the end of the previous month, converted (all or nothing, see <see cref="ConvertedTotalDto"/>).</param>
/// <param name="End">The net worth at the end of the month, converted.</param>
/// <param name="Change">
/// <paramref name="End"/> minus <paramref name="Start"/>, given only when both have an amount. It includes the movement of the exchange
/// rates between the two days, so it can differ from the sum of the lines; <c>null</c> when either point could not be converted.
/// </param>
public sealed record MonthlyReportingSummaryDto(ConvertedTotalDto Start, ConvertedTotalDto End, Money? Change);

/// <summary>
/// The net worth of every currency at one point in time, converted to the reporting currency: either <paramref name="Amount"/> with
/// <paramref name="RateDate"/>, or <paramref name="UnavailableReason"/>. All or nothing: when any currency's rate is missing for the day,
/// the whole point has no amount, because a total without one of its currencies would be wrong; the currency sections stay.
/// <see cref="NetWorthPointDto"/> uses it the same way; <see cref="AllocationSharesDto"/> says what it means there.
/// </summary>
/// <param name="Amount">
/// The sum of the reporting currency's own net worth and the net worth of every foreign currency that is not exactly zero at the point, each
/// converted once at the day's rate (banker's rounding); a currency with a zero net worth there needs no rate. Zero when there is nothing.
/// <c>null</c> when a needed rate is missing.
/// </param>
/// <param name="RateDate">
/// The rate date of that day's single set of rates: the newest publication on or before the day (weekends and holidays make it earlier,
/// never later and never a fallback); <c>null</c> when nothing had to be converted or when <paramref name="Amount"/> is <c>null</c>.
/// </param>
/// <param name="UnavailableReason">The error code that explains a missing <paramref name="Amount"/> (<c>fx.rate_unavailable</c>); otherwise <c>null</c>.</param>
public sealed record ConvertedTotalDto(Money? Amount, DateOnly? RateDate, string? UnavailableReason);
