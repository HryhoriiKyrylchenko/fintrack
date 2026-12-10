using System.Reflection;
using FinTrack.Web.Layout;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Layout;

/// <summary>
/// Navigation from phase 2 (plan 2 C10, step 9): the drawer lists every top-level page; on phones the bottom bar has four of them and
/// "More", whose sheet holds the rest; an item is highlighted exactly as <c>NavLink</c> highlights it; every page can be reached on a phone.
/// </summary>
public class NavigationItemsTests
{
    /// <summary>
    /// The routable pages that are neither a bar nor a More item, each with the page that links to it. A new page must be added to the
    /// navigation or here, naming where it is reached from on a phone.
    /// </summary>
    private static readonly Dictionary<string, string> LinkedPages = new(StringComparer.Ordinal)
    {
        ["accounts/balances"] = "Buckets (Accounts tab: Record balances) and Reconcile (Record balances)",
        ["allocate"] = "Overview (Allocate a payment) and the Repay form (Split the payment instead)",
        ["entries/new"] = "Overview (Add an entry), plan pages (Contribute) and Reconcile (Resolve with an adjustment)",
        ["not-found"] = "the router, for an unknown address",
        ["plans/pause"] = "Plans (Pause plans)",
        ["plans/resume"] = "Plans (Resume all, shown while a pause can be resumed)",
        ["plans/{IdText}"] = "Plans (each plan), the Overview's needs-attention list and the monthly report",
        ["reconcile"] = "Overview (Reconcile) and Buckets (Accounts tab: Reconcile)",
        ["settings/status"] = "Settings (System status)",
    };

    [Fact]
    public void TheDrawer_ListsEveryTopLevelPage_InOrder() =>
        NavigationItems.All.Select(item => item.LabelKey).ShouldBe(
            ["Nav.Overview", "Nav.Buckets", "Nav.Plans", "Nav.Loans", "Nav.Reports", "Nav.Journal", "Nav.Settings"]);

    [Fact]
    public void TheBottomBar_HasOverviewPlansJournalAndReports_InThatOrder() =>
        NavigationItems.Bar.Select(item => item.LabelKey).ShouldBe(["Nav.Overview", "Nav.Plans", "Nav.Journal", "Nav.Reports"]);

    [Fact]
    public void TheMoreSheet_HasBucketsLoansAndSettings_InThatOrder() =>
        NavigationItems.More.Select(item => item.LabelKey).ShouldBe(["Nav.Buckets", "Nav.Loans", "Nav.Settings"]);

    [Fact]
    public void EveryItem_IsInTheBarOrTheSheet_ExactlyOnce_AsItsPlacementSays()
    {
        NavigationItems.Bar.Concat(NavigationItems.More).ShouldBe(NavigationItems.All, ignoreOrder: true);
        NavigationItems.Bar.ShouldAllBe(item => item.Placement == NavigationPlacement.Bar);
        NavigationItems.More.ShouldAllBe(item => item.Placement == NavigationPlacement.More);
    }

    [Fact]
    public void Reports_IsAtReports_WithTheAssessmentIcon()
    {
        NavigationItems.Reports.Href.ShouldBe("reports");
        NavigationItems.Reports.Icon.ShouldBe(MudBlazor.Icons.Material.Outlined.Assessment);
        NavigationItems.Reports.Match.ShouldBe(NavLinkMatch.Prefix);
    }

    [Fact]
    public void EveryLabel_AndTheMoreItem_HaveATextInTheResources()
    {
        NavigationItems.All.ShouldAllBe(item => !L[item.LabelKey].ResourceNotFound);
        L["Nav.More"].ResourceNotFound.ShouldBeFalse();
        L["Nav.More.Label"].ResourceNotFound.ShouldBeFalse();
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("?month=2026-10", true)]
    [InlineData("#top", true)]
    [InlineData("buckets", false)]
    [InlineData("reports", false)]
    public void TheOverview_IsActiveOnlyOnTheStartPage(string path, bool active) =>
        NavigationItems.Overview.IsActive(path).ShouldBe(active);

    [Theory]
    [InlineData("settings", true)]
    [InlineData("Settings", true)]
    [InlineData("settings/status", true)]
    [InlineData("settings?x=1", true)]
    [InlineData("settings#x", true)]
    [InlineData("settingsx", false)]
    [InlineData("settings-old", false)]
    [InlineData("setting", false)]
    [InlineData("", false)]
    public void APrefixItem_IsActiveOnItsPage_AndThePagesUnderIt_NotOnAPageThatOnlyStartsAlike(string path, bool active) =>
        NavigationItems.Settings.IsActive(path).ShouldBe(active);

    [Theory]
    [InlineData("reports", true)]
    [InlineData("reports?month=2026-10", true)]
    [InlineData("plans/0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b", false)]
    public void Reports_IsActiveOnItsPage_WhateverTheMonth(string path, bool active) =>
        NavigationItems.Reports.IsActive(path).ShouldBe(active);

    [Theory]
    [InlineData("buckets", true)]
    [InlineData("buckets?tab=accounts", true)]
    [InlineData("loans", true)]
    [InlineData("settings", true)]
    [InlineData("settings/status", true)]
    [InlineData("", false)]
    [InlineData("plans", false)]
    [InlineData("plans/0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b", false)]
    [InlineData("journal?planId=0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b", false)]
    [InlineData("reports?month=2026-10", false)]
    [InlineData("reconcile?asOf=2026-11-29", false)]
    [InlineData("accounts/balances", false)]
    [InlineData("allocate", false)]
    [InlineData("entries/new?kind=deposit", false)]
    public void More_IsHighlighted_ExactlyWhenTheDrawerHighlightsBucketsLoansOrSettings(string path, bool active)
    {
        NavigationItems.IsMoreActive(path).ShouldBe(active);
        NavigationItems.IsMoreActive(path).ShouldBe(NavigationItems.More.Any(item => item.IsActive(path)));
    }

    [Theory]
    [InlineData("reconcile?asOf=2026-11-29")]
    [InlineData("accounts/balances")]
    [InlineData("allocate")]
    [InlineData("entries/new")]
    public void PagesThatHighlightNothingInTheDrawer_HighlightNothingOnAPhone(string path)
    {
        NavigationItems.All.ShouldAllBe(item => !item.IsActive(path));
        NavigationItems.IsMoreActive(path).ShouldBeFalse();
    }

    [Fact]
    public void EveryPage_IsABarItem_AMoreItem_OrLinkedFromANamedPage()
    {
        var routes = Routes();
        var items = NavigationItems.All.Select(item => item.Href).ToHashSet(StringComparer.Ordinal);

        routes.ShouldNotBeEmpty();
        routes.Where(route => !items.Contains(route) && !LinkedPages.ContainsKey(route)).ShouldBeEmpty();
    }

    [Fact]
    public void EveryNavigationItem_AndEveryLinkedPage_IsARealPage()
    {
        var routes = Routes();

        NavigationItems.All.Select(item => item.Href).Where(href => !routes.Contains(href)).ShouldBeEmpty();
        LinkedPages.Keys.Where(route => !routes.Contains(route)).ShouldBeEmpty();
        LinkedPages.Keys.Where(route => NavigationItems.All.Any(item => item.Href == route)).ShouldBeEmpty();
    }

    [Fact]
    public void TheBulkPageAddresses_AreTheRealRoutes()
    {
        var routes = Routes();

        routes.ShouldContain(FinTrack.Web.Plans.BulkScope.PausePage);
        routes.ShouldContain(FinTrack.Web.Plans.BulkScope.ResumePage);
    }

    private static HashSet<string> Routes() =>
        typeof(NavigationItems).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>(inherit: false))
            .Select(route => route.Template.TrimStart('/'))
            .ToHashSet(StringComparer.Ordinal);
}
