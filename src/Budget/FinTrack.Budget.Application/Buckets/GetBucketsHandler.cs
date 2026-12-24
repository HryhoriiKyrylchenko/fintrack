using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;
using DomainBucket = FinTrack.Budget.Domain.Buckets.Bucket;
using DomainStatus = FinTrack.Budget.Domain.Buckets.BucketStatus;

namespace FinTrack.Budget.Application.Buckets;

/// <summary>
/// Answers <see cref="GetBuckets"/>: the owner's buckets as created (by creation time, then ID, so
/// buckets created in one commit keep a stable order); archived ones only on request. The journal is replayed only when a listed
/// bucket has a goal (plan 2 C16).
/// </summary>
public sealed class GetBucketsHandler(BudgetStateLoader loader, IClock clock) : IQueryHandler<GetBuckets, Result<IReadOnlyList<BucketDto>>>
{
    /// <inheritdoc />
    public async ValueTask<Result<IReadOnlyList<BucketDto>>> Handle(GetBuckets query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult<IReadOnlyList<BucketDto>>();
        }

        var snapshot = loaded.Value;
        List<DomainBucket> listed =
        [
            .. snapshot.Buckets
                .Where(bucket => query.IncludeArchived || bucket.Status == DomainStatus.Active)
                .OrderBy(bucket => bucket.CreatedAt)
                .ThenBy(bucket => bucket.Id),
        ];

        // Without settings there is no "today", and no goal can have been set.
        var state = snapshot.Settings is { } settings && listed.Exists(bucket => bucket.TargetMonth is not null)
            ? snapshot.StateAsOf(settings.Today(clock.UtcNow))
            : null;

        IReadOnlyList<BucketDto> buckets =
        [
            .. listed.Select(bucket => BucketContractMapping.ToDto(bucket) with { Goal = BucketContractMapping.ToContract(state?.GoalOf(bucket)) }),
        ];

        return Result.Ok(buckets);
    }
}
