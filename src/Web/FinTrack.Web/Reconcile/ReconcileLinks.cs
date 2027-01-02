using System.Globalization;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Forms;

namespace FinTrack.Web.Reconcile;

/// <summary>The addresses that lead to, from and around the reconciliation, in one place so every screen builds them alike.</summary>
public static class ReconcileLinks
{
    /// <summary>The Accounts tab of the Buckets screen.</summary>
    public const string AccountsTab = "buckets?tab=accounts";

    /// <summary>The reconciliation, without a day (the page then starts on today and puts the day in its address).</summary>
    public const string ReconcileToday = "reconcile";

    /// <summary>The "Record balances" page, without a day (it starts on today).</summary>
    public static readonly FormLink RecordBalancesToday = new FormLink("accounts/balances");

    /// <summary>The reconciliation of <paramref name="asOf"/>.</summary>
    public static string Reconcile(DateOnly asOf) => "reconcile?asOf=" + Day(asOf);

    /// <summary>The "Record balances" page, starting on <paramref name="day"/>.</summary>
    public static FormLink RecordBalances(DateOnly day) => new FormLink("accounts/balances?date=" + Day(day));

    /// <summary>
    /// The adjustment form that settles the difference of <paramref name="currency"/> on <paramref name="asOf"/>. Only the day and the
    /// currency are in the address; the form asks the Api for the amount and the direction again. A group's form also names the group by
    /// <paramref name="groupBucketId"/>, its first bucket (plan 2 C24); without it the form is the rest's.
    /// </summary>
    public static FormLink Resolve(DateOnly asOf, Currency currency, Guid? groupBucketId = null)
    {
        ArgumentNullException.ThrowIfNull(currency);
        var href = $"kind=adjust&reconcile={Day(asOf)}&currency={Uri.EscapeDataString(currency.Code)}";
        return new FormLink("entries/new?" + (groupBucketId is { } id ? href + "&group=" + id.ToString("D") : href));
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
