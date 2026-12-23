using FinTrack.Accounts.Contracts.V1;
using FinTrack.Web.Api;

namespace FinTrack.Web.Accounts;

/// <summary>The account endpoints of the Api (<c>/api/v1/accounts</c>), through <see cref="ApiClient"/>.</summary>
public sealed class AccountsClient(ApiClient api)
{
    private const string Path = "v1/accounts";

    /// <summary>The owner's accounts, oldest first, each with its latest recorded balance; archived ones only when <paramref name="includeArchived"/>.</summary>
    public Task<ApiResult<IReadOnlyList<AccountDto>>> ListAsync(bool includeArchived, CancellationToken cancellationToken) =>
        api.GetAsync<IReadOnlyList<AccountDto>>(includeArchived ? Path + "?includeArchived=true" : Path, cancellationToken);

    /// <summary>Creates an account; repeating the same request changes nothing.</summary>
    public Task<ApiResult> CreateAsync(CreateAccountRequest request, CancellationToken cancellationToken) =>
        api.PostAsync(Path, request, cancellationToken);

    /// <summary>Renames the account <paramref name="id"/>.</summary>
    public Task<ApiResult> RenameAsync(Guid id, RenameAccountRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/rename", request, cancellationToken);

    /// <summary>Sets the purpose of the account <paramref name="id"/>; setting the current one changes nothing.</summary>
    public Task<ApiResult> SetPurposeAsync(Guid id, SetAccountPurposeRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/purpose", request, cancellationToken);

    /// <summary>Archives the account <paramref name="id"/>; only an account whose latest balance is zero or missing can be archived (<c>account.not_empty</c>).</summary>
    public Task<ApiResult> ArchiveAsync(Guid id, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/archive", cancellationToken);

    /// <summary>Makes the archived account <paramref name="id"/> active again; refused while an active account has its name (<c>account.name_taken</c>).</summary>
    public Task<ApiResult> UnarchiveAsync(Guid id, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/{id:D}/unarchive", cancellationToken);

    /// <summary>Records the balances of one or more accounts as read on one day; repeating the same request writes nothing.</summary>
    public Task<ApiResult> RecordBalancesAsync(RecordAccountBalancesRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/balances", request, cancellationToken);

    /// <summary>The balances recorded for the account <paramref name="id"/>, newest first, reversed ones with the reversal that cancelled them (<c>account.not_found</c> for an account the owner does not have).</summary>
    public Task<ApiResult<IReadOnlyList<BalanceObservationDto>>> BalanceHistoryAsync(Guid id, CancellationToken cancellationToken) =>
        api.GetAsync<IReadOnlyList<BalanceObservationDto>>($"{Path}/{id:D}/balances", cancellationToken);

    /// <summary>Cancels one recorded balance; repeating the same request writes nothing. Refused for an archived account (<c>account.archived</c>) and a balance reversed already (<c>entry.already_reversed</c>).</summary>
    public Task<ApiResult> ReverseBalanceAsync(ReverseBalanceObservationRequest request, CancellationToken cancellationToken) =>
        api.PostAsync($"{Path}/balances/reversals", request, cancellationToken);
}
