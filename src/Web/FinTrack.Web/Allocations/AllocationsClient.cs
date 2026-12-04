using FinTrack.Budget.Contracts.V1.Allocations;
using FinTrack.Web.Api;

namespace FinTrack.Web.Allocations;

/// <summary>The allocation endpoints of the Api (<c>/api/v1/allocations</c>), through <see cref="ApiClient"/>.</summary>
public sealed class AllocationsClient(ApiClient api)
{
    private const string Path = "v1/allocations";

    /// <summary>The proposed split of a payment: a read, nothing is written.</summary>
    public Task<ApiResult<AllocationPreviewDto>> PreviewAsync(PreviewAllocation request, CancellationToken cancellationToken) =>
        api.PostAsync<PreviewAllocation, AllocationPreviewDto>(Path + "/preview", request, cancellationToken);

    /// <summary>Writes the confirmed lines in one commit; a repeat with the same IDs and content writes nothing and succeeds.</summary>
    public Task<ApiResult> AllocateAsync(AllocatePaymentRequest request, CancellationToken cancellationToken) =>
        api.PostAsync(Path, request, cancellationToken);
}
