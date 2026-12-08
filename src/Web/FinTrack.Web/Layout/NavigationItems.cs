using Microsoft.AspNetCore.Components.Routing;
using MudBlazor;

namespace FinTrack.Web.Layout;

/// <summary>Where a top-level page sits in the bottom navigation on phones (plan 2 C10).</summary>
public enum NavigationPlacement
{
    /// <summary>An item of the bottom bar itself.</summary>
    Bar,

    /// <summary>An item of the sheet that "More" opens.</summary>
    More,
}

/// <summary>
/// The top-level pages, shown in the drawer (desktop) and the bottom navigation (mobile). Only pages that exist are listed; DESIGN 8
/// gives the full order as they arrive: Overview, Buckets, Plans, Loans, Investments, Reports, Journal, Settings. On phones (plan 2 C10)
/// the bottom bar holds <see cref="Bar"/> and a "More" item whose sheet holds <see cref="More"/>.
/// </summary>
public static class NavigationItems
{
    /// <summary>The start page.</summary>
    public static NavigationItem Overview { get; } = new("", "Nav.Overview", Icons.Material.Outlined.Dashboard, NavLinkMatch.All, NavigationPlacement.Bar);

    /// <summary>Buckets, with their Accounts tab.</summary>
    public static NavigationItem Buckets { get; } = new("buckets", "Nav.Buckets", Icons.Material.Outlined.Savings, NavLinkMatch.Prefix, NavigationPlacement.More);

    /// <summary>Contribution plans and their detail pages.</summary>
    public static NavigationItem Plans { get; } = new("plans", "Nav.Plans", Icons.Material.Outlined.EventRepeat, NavLinkMatch.Prefix, NavigationPlacement.Bar);

    /// <summary>Loans between buckets and to the outside.</summary>
    public static NavigationItem Loans { get; } = new("loans", "Nav.Loans", Icons.Material.Outlined.Handshake, NavLinkMatch.Prefix, NavigationPlacement.More);

    /// <summary>Reports (plan 2 step 9).</summary>
    public static NavigationItem Reports { get; } = new("reports", "Nav.Reports", Icons.Material.Outlined.Assessment, NavLinkMatch.Prefix, NavigationPlacement.Bar);

    /// <summary>The journal.</summary>
    public static NavigationItem Journal { get; } = new("journal", "Nav.Journal", Icons.Material.Outlined.ReceiptLong, NavLinkMatch.Prefix, NavigationPlacement.Bar);

    /// <summary>Settings and, under it, the status page.</summary>
    public static NavigationItem Settings { get; } = new("settings", "Nav.Settings", Icons.Material.Outlined.Settings, NavLinkMatch.Prefix, NavigationPlacement.More);

    /// <summary>All items, in the drawer's order.</summary>
    public static IReadOnlyList<NavigationItem> All { get; } = [Overview, Buckets, Plans, Loans, Reports, Journal, Settings];

    /// <summary>The items of the bottom bar on phones, in its order (the "More" item follows them).</summary>
    public static IReadOnlyList<NavigationItem> Bar { get; } = [Overview, Plans, Journal, Reports];

    /// <summary>The items of the "More" sheet on phones, in the drawer's order.</summary>
    public static IReadOnlyList<NavigationItem> More { get; } = [Buckets, Loans, Settings];

    /// <summary>
    /// Whether "More" is highlighted on <paramref name="relativePath"/>: exactly when the drawer highlights one of its items, so pages
    /// that highlight nothing in the drawer (the reconciliation, for example) highlight nothing here either.
    /// </summary>
    /// <param name="relativePath">The address relative to the app's base address, with its query (<c>buckets?tab=accounts</c>).</param>
    public static bool IsMoreActive(string relativePath) => More.Any(item => item.IsActive(relativePath));
}

/// <summary>One navigation entry.</summary>
/// <param name="Href">The page address, relative to the base address (empty for the start page).</param>
/// <param name="LabelKey">The resource key of the label.</param>
/// <param name="Icon">The Material icon.</param>
/// <param name="Match">Whether the item is active only on its own page or also on the pages under it (Settings and its status page).</param>
/// <param name="Placement">Whether the item sits in the bottom bar or in the "More" sheet on phones.</param>
public sealed record NavigationItem(string Href, string LabelKey, string Icon, NavLinkMatch Match, NavigationPlacement Placement)
{
    /// <summary>
    /// Whether the item is highlighted on <paramref name="relativePath"/>, as <c>NavLink</c> decides it in .NET 10: letter case is
    /// ignored; <see cref="NavLinkMatch.All"/> matches the address itself whatever its query or fragment; <see cref="NavLinkMatch.Prefix"/>
    /// also matches an address that continues after the item's address with a separator (<c>settings/status</c>,
    /// <c>buckets?tab=accounts</c>), never one that only starts with the same letters (<c>plansx</c>).
    /// </summary>
    /// <param name="relativePath">The address relative to the app's base address, with its query.</param>
    public bool IsActive(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        if (string.Equals(relativePath, Href, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (Match == NavLinkMatch.Prefix)
        {
            return relativePath.Length > Href.Length
                && relativePath.StartsWith(Href, StringComparison.OrdinalIgnoreCase)
                && (Href.Length == 0 || !IsUnreserved(relativePath[Href.Length]));
        }

        var end = relativePath.IndexOfAny(['?', '#']);
        return end >= 0 && string.Equals(relativePath[..end], Href, StringComparison.OrdinalIgnoreCase);
    }

    // RFC 3986 unreserved characters: a letter, digit, '-', '.', '_' or '~' after the item's address continues its name.
    private static bool IsUnreserved(char character) => char.IsAsciiLetterOrDigit(character) || character is '-' or '.' or '_' or '~';
}
