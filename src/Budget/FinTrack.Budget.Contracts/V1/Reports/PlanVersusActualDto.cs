using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Contracts.V1.Reports;

/// <summary>
/// The answer to <see cref="GetPlanVersusActual"/>, version 1 of the contract. It is "as known today" (plan 2 C6): the accruals come
/// from today's definitions of the plans. Deposits and transfers not linked to a plan are not in it.
/// </summary>
/// <param name="KnownOn">Today in the owner's time zone: the day "as known today" refers to.</param>
/// <param name="From">The first month of the range, as resolved (the default filled in).</param>
/// <param name="To">The last month of the range, as resolved.</param>
/// <param name="Buckets">
/// One series per bucket with a plan that covers a month of the range or has a non-zero accrual or contribution in it, in the order the
/// buckets were created.
/// </param>
/// <param name="Currencies">The totals of <paramref name="Buckets"/> per currency (never converted): the reporting currency first, then by code.</param>
public sealed record PlanVersusActualDto(
    DateOnly KnownOn,
    YearMonth From,
    YearMonth To,
    IReadOnlyList<PlanVersusActualBucketDto> Buckets,
    IReadOnlyList<PlanVersusActualCurrencyDto> Currencies);

/// <summary>One bucket's series: the sum over its plans.</summary>
/// <param name="BucketId">The bucket (a GUID string in JSON).</param>
/// <param name="BucketName">The bucket's name today.</param>
/// <param name="Currency">The bucket's currency. JSON: its code.</param>
/// <param name="Points">One point per month of the range, oldest first.</param>
public sealed record PlanVersusActualBucketDto(
    Guid BucketId,
    string BucketName,
    Currency Currency,
    IReadOnlyList<PlanVersusActualPointDto> Points);

/// <summary>One currency's totals.</summary>
/// <param name="Currency">The currency. JSON: its code.</param>
/// <param name="Points">One point per month of the range, oldest first.</param>
public sealed record PlanVersusActualCurrencyDto(Currency Currency, IReadOnlyList<PlanVersusActualPointDto> Points);

/// <summary>One month of a series.</summary>
/// <param name="Month">The month. The current month's accrual is the whole month's.</param>
/// <param name="Accrued">What the plans accrued in the month, after pauses and limit caps.</param>
/// <param name="Contributed">The deposits and transfers linked to the plans and dated in the month.</param>
public sealed record PlanVersusActualPointDto(YearMonth Month, Money Accrued, Money Contributed);
