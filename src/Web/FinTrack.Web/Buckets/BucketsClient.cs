using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Web.Api;

namespace FinTrack.Web.Buckets;

/// <summary>The bucket endpoints of the Api (<c>/api/v1/buckets</c>), through <see cref="ApiClient"/>.</summary>
public sealed class BucketsClient(ApiClient api)
{
    private const string Path = "v1/buckets";

    /// <summary>The owner's buckets, oldest first; archived ones only when <paramref name="includeArchived"/>.</summary>
    public Task<ApiResult<IReadOnlyList<BucketDto>>> ListAsync(bool includeArchived, CancellationToken cancellationToken) =>
        api.GetAsync<IReadOnlyList<BucketDto>>(includeArchived ? Path + "?includeArchived=true" : Path, cancellationToken);

    /// <summary>Creates a bucket; repeating the same request changes nothing.</summary>
    public Task<ApiResult> CreateAsync(CreateBucketRequest request, CancellationToken cancellationToken) =>
        api.PostAsync(Path, request, cancellationToken);

    /// <summary>Renames the bucket <paramref name="id"/>.</summary>
    public Task<ApiResult> RenameAsync(Guid id, RenameBucketRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/rename", request, cancellationToken);

    /// <summary>Sets or (without a priority in the request) clears the priority of the bucket <paramref name="id"/>.</summary>
    public Task<ApiResult> SetPriorityAsync(Guid id, SetBucketPriorityRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/priority", request, cancellationToken);

    /// <summary>Archives the bucket <paramref name="id"/>; only an empty bucket can be archived (<c>bucket.not_empty</c>).</summary>
    public Task<ApiResult> ArchiveAsync(Guid id, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/archive", cancellationToken);

    /// <summary>Makes the archived bucket <paramref name="id"/> active again; refused while an active bucket has its name (<c>bucket.name_taken</c>).</summary>
    public Task<ApiResult> UnarchiveAsync(Guid id, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/unarchive", cancellationToken);

    /// <summary>Sets the home accounts of the bucket <paramref name="id"/>; an empty list clears them.</summary>
    public Task<ApiResult> SetHomeAccountsAsync(Guid id, SetBucketHomeAccountsRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/home-accounts", request, cancellationToken);

    /// <summary>Sets, changes or (without a limit in the request) removes the limit of the bucket <paramref name="id"/> from a day on.</summary>
    public Task<ApiResult> SetLimitAsync(Guid id, SetBucketLimitRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/limit", request, cancellationToken);

    /// <summary>Sets or (without a month in the request) clears the goal date of the bucket <paramref name="id"/>; setting one needs a limit in force.</summary>
    public Task<ApiResult> SetGoalAsync(Guid id, SetBucketGoalRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/goal", request, cancellationToken);
}
