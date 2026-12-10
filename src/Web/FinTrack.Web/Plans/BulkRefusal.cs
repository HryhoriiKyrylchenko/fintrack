using System.Globalization;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Web.Api;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Plans;

/// <summary>
/// What the Api answered to a bulk pause or resume that was not accepted (plan 2 step 11, C12): the code with its parameters, and
/// the plan it names. A refusal writes nothing (all or nothing); the first refused plan carries a <c>planId</c> parameter, which the
/// screen turns into the plan's description from the rows it has loaded. A failure of the connection is not a refusal: the Api may
/// or may not have written, so the screen does not say that nothing was written (a send again is a repeat, and writes once).
/// </summary>
/// <param name="Error">The code and its parameters.</param>
public sealed record BulkRefusal(ErrorInfo Error)
{
    /// <summary>The name of the parameter that names the plan a refusal is about.</summary>
    public const string PlanIdParameter = "planId";

    /// <summary>The plan the refusal names, or <c>null</c> when the code is not about one plan (<c>entry.date_in_future</c>, <c>entry.id_reused</c>).</summary>
    public Guid? PlanId => Error.Parameters.TryGetValue(PlanIdParameter, out var text) && Guid.TryParse(text, out var id) ? id : null;

    /// <summary>Whether the failure says nothing about the write: the Api could not be reached or answered something unexpected.</summary>
    public bool IsTransportFailure => Error.Code is ApiClient.ApiUnreachable or ApiClient.UnexpectedResponse or ApiClient.ServerError;

    /// <summary>
    /// Whether Confirm stays available: after a failure of the connection, or a <c>concurrency.conflict</c> (nothing was written, the same
    /// IDs are safe to send again). Any other refusal would come again until the owner changes something, which clears it.
    /// </summary>
    public bool CanSendAgain => IsTransportFailure || Error.Code == ErrorCodes.ConcurrencyConflict;

    /// <summary>
    /// The sentence before the code's text: "Nothing was written. Refused for &lt;plan&gt;.", or "Nothing was written." without a plan;
    /// <c>null</c> for a failure of the connection. A plan the rows do not have is "Unknown plan".
    /// </summary>
    public string? Heading(IEnumerable<PlanRow> rows, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        if (IsTransportFailure)
        {
            return null;
        }

        if (PlanId is not { } id)
        {
            return localizer["Plans.Bulk.NothingWritten"];
        }

        var plan = rows.FirstOrDefault(row => row.Plan.Id == id)?.Describe(localizer, culture) ?? localizer["Plans.Bulk.UnknownPlan"].Value;
        return localizer["Plans.Bulk.RefusedFor", plan];
    }

    /// <summary>The code's text, with its parameters (<c>plan.past_period_changed</c> names the month).</summary>
    public string Text(IStringLocalizer<SharedResource> localizer, CultureInfo culture) => SharedResource.ErrorText(localizer, Error, culture);
}
