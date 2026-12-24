using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Application.Reports;

/// <summary>
/// Answers <see cref="GetPlanVersusActual"/> (plan 2 step 23, C6): every plan of today's state, month by month, through
/// <see cref="PlanSchedule.ActivityIn"/>, summed per bucket and per currency. Read only.
/// </summary>
public sealed class GetPlanVersusActualHandler(BudgetStateLoader loader, IClock clock)
    : IQueryHandler<GetPlanVersusActual, Result<PlanVersusActualDto>>
{
    /// <inheritdoc />
    public async ValueTask<Result<PlanVersusActualDto>> Handle(GetPlanVersusActual query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<PlanVersusActualDto>();
        }

        var snapshot = loaded.Value;
        if (snapshot.Settings is not { } settings)
        {
            return Result.Fail<PlanVersusActualDto>(AppError.NotFound(BudgetErrorCodes.SettingsNotFound));
        }

        var today = settings.Today(clock.UtcNow);
        var range = ReportRange.Resolve(query.From, query.To, YearMonth.FromDate(today));
        if (range.IsFailed)
        {
            return range.ToResult<PlanVersusActualDto>();
        }

        if (query.BucketId is { } bucketId && snapshot.FindBucket(bucketId) is null)
        {
            return Result.Fail<PlanVersusActualDto>(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        var months = range.Value.Months;
        var plans = snapshot.StateAsOf(today).Plans.ToLookup(plan => plan.BucketId);
        IReadOnlyList<PlanVersusActualBucketDto> buckets =
        [
            .. snapshot.Buckets
                .Where(bucket => query.BucketId is null || bucket.Id == query.BucketId)
                .OrderBy(bucket => bucket.CreatedAt)
                .ThenBy(bucket => bucket.Id)
                .Select(bucket => Series(bucket, [.. plans[bucket.BucketId]], months))
                .OfType<PlanVersusActualBucketDto>(),
        ];

        IReadOnlyList<PlanVersusActualCurrencyDto> currencies =
        [
            .. buckets
                .Select(bucket => bucket.Currency)
                .Distinct()
                .ReportOrder(settings.ReportingCurrency)
                .Select(currency => Total(currency, [.. buckets.Where(bucket => bucket.Currency == currency)], months)),
        ];

        return Result.Ok(new PlanVersusActualDto(today, range.Value.From, range.Value.To, buckets, currencies));
    }

    // The bucket's series, or null when none of its plans covers a month of the range and it has no figure in it.
    private static PlanVersusActualBucketDto? Series(Bucket bucket, List<Plan> plans, IReadOnlyList<YearMonth> months)
    {
        if (plans.Count == 0)
        {
            return null;
        }

        var activities = plans.Select(plan => PlanSchedule.ActivityIn(plan, months)).ToList();
        var zero = Money.Zero(bucket.Currency);
        IReadOnlyList<PlanVersusActualPointDto> points =
        [
            .. months.Select((month, index) => new PlanVersusActualPointDto(
                month,
                activities.Aggregate(zero, (sum, activity) => sum + activity[index].Accrued),
                activities.Aggregate(zero, (sum, activity) => sum + activity[index].Contributed))),
        ];

        var listed = points.Any(point => point.Accrued.Amount != 0m || point.Contributed.Amount != 0m)
            || plans.Any(plan => PlanMonths.CoversAny(plan, months[0], months[^1]));
        if (!listed)
        {
            return null;
        }

        // Plans are never on Unallocated, the only bucket without a name.
        var name = bucket.Name ?? throw new InvalidOperationException($"A plan is on the system bucket {bucket.BucketId}, which has no name.");
        return new PlanVersusActualBucketDto(bucket.Id, name, bucket.Currency, points);
    }

    private static PlanVersusActualCurrencyDto Total(Currency currency, List<PlanVersusActualBucketDto> buckets, IReadOnlyList<YearMonth> months) =>
        new(
            currency,
            [
                .. months.Select((month, index) => new PlanVersusActualPointDto(
                    month,
                    buckets.Aggregate(Money.Zero(currency), (sum, bucket) => sum + bucket.Points[index].Accrued),
                    buckets.Aggregate(Money.Zero(currency), (sum, bucket) => sum + bucket.Points[index].Contributed))),
            ]);
}
