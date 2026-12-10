using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Web.Api;

namespace FinTrack.Web.Plans;

/// <summary>The plan endpoints of the Api (<c>/api/v1/plans</c>), through <see cref="ApiClient"/>.</summary>
public sealed class PlansClient(ApiClient api)
{
    private const string Path = "v1/plans";

    /// <summary>The owner's plans in the order they were created; ended plans that owe nothing only when <paramref name="includeEnded"/>.</summary>
    public Task<ApiResult<IReadOnlyList<PlanDto>>> ListAsync(bool includeEnded, CancellationToken cancellationToken) =>
        api.GetAsync<IReadOnlyList<PlanDto>>(includeEnded ? Path + "?includeEnded=true" : Path, cancellationToken);

    /// <summary>One plan with its versions, pauses and period table; <c>plan.not_found</c> for an unknown one.</summary>
    public Task<ApiResult<PlanDetailDto>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        api.GetAsync<PlanDetailDto>($"{Path}/{id:D}", cancellationToken);

    /// <summary>Creates a plan; repeating the same request changes nothing.</summary>
    public Task<ApiResult> CreateAsync(CreatePlanRequest request, CancellationToken cancellationToken) =>
        api.PostAsync(Path, request, cancellationToken);

    /// <summary>Gives the plan <paramref name="planId"/> a new monthly amount from a month on.</summary>
    public Task<ApiResult> ChangeAmountAsync(Guid planId, ChangePlanAmountRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{planId:D}/amount", request, cancellationToken);

    /// <summary>Sets or removes the last month of the plan <paramref name="planId"/>.</summary>
    public Task<ApiResult> SetEndAsync(Guid planId, SetPlanEndRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{planId:D}/end", request, cancellationToken);

    /// <summary>Pauses the plan <paramref name="planId"/>.</summary>
    public Task<ApiResult> PauseAsync(Guid planId, PausePlanRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{planId:D}/pauses", request, cancellationToken);

    /// <summary>Changes a pause of the plan, which is also how it is resumed.</summary>
    public Task<ApiResult> ChangePauseAsync(Guid planId, Guid pauseId, ChangePlanPauseRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{planId:D}/pauses/{pauseId:D}", request, cancellationToken);

    /// <summary>Pauses several plans in one group, all or nothing (<c>POST v1/plans/pauses</c>); repeating the same request changes nothing.</summary>
    public Task<ApiResult> PausePlansAsync(PausePlansRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/pauses", request, cancellationToken);

    /// <summary>Changes or resumes several pauses in one group, all or nothing (<c>POST v1/plans/pauses/changes</c>).</summary>
    public Task<ApiResult> ChangePausesAsync(ChangePlanPausesRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/pauses/changes", request, cancellationToken);

    /// <summary>Writes off part of the plan's shortfall; no money moves.</summary>
    public Task<ApiResult> WaiveAsync(Guid planId, WaiveShortfallRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{planId:D}/waivers", request, cancellationToken);
}
