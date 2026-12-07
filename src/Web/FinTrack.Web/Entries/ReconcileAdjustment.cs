using System.Globalization;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Reconcile;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Entries;

/// <summary>
/// What the address of the adjustment form asks for when it comes from "Resolve with an adjustment" (<c>entries/new?kind=adjust&amp;reconcile=&lt;day&gt;&amp;currency=&lt;code&gt;</c>):
/// only the day and the currency. The amount and the direction are never in the address; the form asks the Api again
/// (<see cref="ReconcileAdjustment.From"/>), so a stale link never prefills an old amount.
/// </summary>
/// <param name="AsOf">The day of the reconciliation, also the date of the adjustment.</param>
/// <param name="Currency">The currency whose difference is to be settled.</param>
public sealed record ReconcileRequest(DateOnly AsOf, Currency Currency)
{
    /// <summary>
    /// The request in an address, or <c>null</c> when it is not one: the kind must be <c>adjust</c>, the day a <c>yyyy-MM-dd</c> day not
    /// after <paramref name="today"/>, the currency a known code. Then the ordinary form is shown.
    /// </summary>
    public static ReconcileRequest? FromQuery(string? kind, string? reconcile, string? currency, DateOnly today)
    {
        if (!string.Equals(kind, "adjust", StringComparison.OrdinalIgnoreCase)
            || !DateOnly.TryParseExact(reconcile, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var asOf)
            || asOf > today)
        {
            return null;
        }

        var parsed = Currency.FromCode(currency);
        return parsed.IsSuccess ? new ReconcileRequest(asOf, parsed.Value) : null;
    }
}

/// <summary>
/// The adjustment the Api proposes for one currency on one day (plan 2 step 5): the amount, direction and date are fixed, the bucket is
/// chosen among the savings buckets of the currency and its <c>Unallocated</c> (preselected when the Api names it), and the note is
/// prefilled. Built from the Api's own answer, never from the address.
/// </summary>
public sealed class ReconcileAdjustment
{
    private ReconcileAdjustment(DateOnly asOf, Currency currency, Money amount, AdjustmentDirection direction, Currency? unallocated)
    {
        AsOf = asOf;
        Currency = currency;
        Amount = amount;
        Direction = direction;
        Unallocated = unallocated;
    }

    /// <summary>The day of the reconciliation, and the adjustment's date.</summary>
    public DateOnly AsOf { get; }

    /// <summary>The currency of the buckets that may be chosen.</summary>
    public Currency Currency { get; }

    /// <summary>The absolute difference, above zero.</summary>
    public Money Amount { get; }

    /// <summary>Whether the adjustment raises or lowers the bucket.</summary>
    public AdjustmentDirection Direction { get; }

    /// <summary>The currency of the <c>Unallocated</c> bucket the Api preselects, or <c>null</c> when the owner must choose.</summary>
    public Currency? Unallocated { get; }

    /// <summary>Whether the form says "Choose a bucket that holds at least ...": the Api preselected none.</summary>
    public bool ChooseBucketHint => Unallocated is null;

    /// <summary>The address of the reconciliation this adjustment settles (to go back to, and to go to after the write).</summary>
    public string BackHref => ReconcileLinks.Reconcile(AsOf);

    /// <summary>
    /// The proposal for <paramref name="request"/> in <paramref name="answer"/> (the Api's reading on that day), or <c>null</c> when the
    /// currency has no row or its row has no proposal any more (settled, or a reason now set).
    /// </summary>
    public static ReconcileAdjustment? From(ReconcileRequest request, IReadOnlyList<ReconciliationDto> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(answer);

        return answer.FirstOrDefault(row => row.Currency == request.Currency)?.ProposedAdjustment is { } proposal
            ? new ReconcileAdjustment(request.AsOf, request.Currency, proposal.Amount, proposal.Direction, proposal.Unallocated)
            : null;
    }

    /// <summary>The note the form starts with: "Reconciliation on 11/29/2026"; the owner may change it.</summary>
    public string NoteText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer["Reconcile.AdjustNote", AsOf.ToString("d", culture)];
    }
}
