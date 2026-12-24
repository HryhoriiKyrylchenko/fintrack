using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Contracts.V1.Buckets;

/// <summary>
/// A bucket's goal with its computed figures (plan 2 C16): reach the bucket's limit by a month. Computed on each read, as of the owner's
/// today; only the target month is stored.
/// </summary>
/// <param name="TargetMonth">The month by which the limit is to be reached (<c>yyyy-MM</c>).</param>
/// <param name="RequiredMonthly">
/// What to add in each month from the current one through the target, both included, to reach the limit in force today from
/// <c>NetContributed</c>, rounded up to the minor unit; zero when the limit is reached. <c>null</c> when no limit is in force any more, or
/// when the target month has passed and the limit is not reached.
/// </param>
/// <param name="ForecastMonth">
/// The first month the limit is reached if exactly what the bucket's plans ask for is paid: the current month when it is reached already
/// or what is due now reaches it. <c>null</c> without a limit, or when the plans never get there (or not within 1200 months).
/// Approximate while a waiver of one of the plans is in effect (ARCHITECTURE 4.6).
/// </param>
public sealed record GoalDto(YearMonth TargetMonth, Money? RequiredMonthly = null, YearMonth? ForecastMonth = null);
