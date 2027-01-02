using FinTrack.Web.Reconcile;

namespace FinTrack.Web.Forms;

/// <summary>
/// Where a form returns after saving (plan 2c E20): the query value <c>from</c> of its address, taken only when it is a page of
/// the app. So a crafted link cannot send the owner elsewhere, or back to a form.
/// </summary>
public static class ReturnAddress
{
    /// <summary>The start page, relative to the base address; also what anything that is not a page means.</summary>
    public const string Overview = "";

    /// <summary>The pages a form may return to, besides a plan's page (<c>plans/&lt;id&gt;</c>). The three forms are left out.</summary>
    public static IReadOnlyList<string> Pages { get; } =
        [Overview, "buckets", "journal", "loans", "plans", "plans/pause", "plans/resume", "reconcile", "reports", "settings", "settings/status"];

    /// <summary>The page <paramref name="from"/> names, with its query as given; <see cref="Overview"/> when it names none.</summary>
    public static string Of(string? from)
    {
        // Encoded slashes and backslashes are refused: something that decodes once more could read them as a way out.
        if (from is null
            || from.Any(character => char.IsControl(character) || character == '\\')
            || from.Contains("%2f", StringComparison.OrdinalIgnoreCase)
            || from.Contains("%5c", StringComparison.OrdinalIgnoreCase))
        {
            return Overview;
        }

        return IsPage(PathOf(from)) ? from : Overview;
    }

    /// <summary>Where "Record balances" returns: the reconciliation it was opened from, otherwise the Accounts tab.</summary>
    public static string OfBalances(string? from) => IsReconcile(Of(from)) ? Of(from) : ReconcileLinks.AccountsTab;

    /// <summary>Whether <paramref name="address"/> is the reconciliation.</summary>
    public static bool IsReconcile(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return string.Equals(PathOf(address), ReconcileLinks.ReconcileToday, StringComparison.OrdinalIgnoreCase);
    }

    private static string PathOf(string address) => address.Split('?', 2)[0];

    private static bool IsPage(string path) =>
        Pages.Contains(path, StringComparer.OrdinalIgnoreCase)
        || (path.StartsWith("plans/", StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(path["plans/".Length..], "D", out _));
}
