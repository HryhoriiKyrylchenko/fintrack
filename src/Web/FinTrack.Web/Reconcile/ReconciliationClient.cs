using System.Globalization;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Web.Api;

namespace FinTrack.Web.Reconcile;

/// <summary>The reconciliation endpoint of the Api (<c>GET /api/v1/reconciliation</c>), through <see cref="ApiClient"/>.</summary>
public sealed class ReconciliationClient(ApiClient api)
{
    /// <summary>
    /// The reconciliation of every currency on <paramref name="asOf"/>, ordered by currency code. The day is always sent, so what the page
    /// shows is the day in its address and never the server's idea of "today".
    /// </summary>
    public Task<ApiResult<IReadOnlyList<ReconciliationDto>>> GetAsync(DateOnly asOf, CancellationToken cancellationToken) =>
        api.GetAsync<IReadOnlyList<ReconciliationDto>>("v1/reconciliation?asOf=" + asOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), cancellationToken);
}
