using CsCheck;
using FinTrack.Web.Forms;

namespace FinTrack.Web.Tests.Forms;

/// <summary>Where a form returns to (plan 2c E20): only a page of the app, whatever the address says.</summary>
public class ReturnAddressTests
{
    private const string Plan = "0198c000-0000-7000-8000-000000000001";

    [Theory]
    [InlineData("")]
    [InlineData("plans")]
    [InlineData("plans/" + Plan)]
    [InlineData("plans/pause")]
    [InlineData("plans/resume?bucket=" + Plan)]
    [InlineData("loans")]
    [InlineData("journal?bucketId=" + Plan + "&planId=" + Plan)]
    [InlineData("reports?tab=bucket&period=1y&bucket=" + Plan)]
    [InlineData("reports?month=2027-01")]
    [InlineData("reconcile?asOf=2027-01-02")]
    [InlineData("buckets?tab=accounts")]
    [InlineData("settings")]
    [InlineData("settings/status")]
    public void APageOfTheApp_IsTakenAsItIs(string from) => ReturnAddress.Of(from).ShouldBe(from);

    [Theory]
    [InlineData(null)]
    [InlineData("https://example.org/plans")]
    [InlineData("http:plans")]
    [InlineData("javascript:alert(1)")]
    [InlineData("//example.org")]
    [InlineData("//example.org/plans")]
    [InlineData("/plans")]
    [InlineData("plans\\..")]
    [InlineData("\\\\example.org")]
    [InlineData("journal?x=%2F%2Fexample.org")]
    [InlineData("journal?x=%5cexample.org")]
    [InlineData("plans%2Fpause")]
    [InlineData("plans\n")]
    [InlineData("journal?x=\t")]
    [InlineData("entries/new")]
    [InlineData("entries/new?kind=spend")]
    [InlineData("ENTRIES/NEW")]
    [InlineData("allocate?amount=1")]
    [InlineData("accounts/balances")]
    [InlineData("plans/../entries/new")]
    [InlineData("plans/not-an-id")]
    [InlineData("not-found")]
    [InlineData("nowhere")]
    [InlineData(" plans")]
    public void AnythingElse_MeansTheOverview(string? from) => ReturnAddress.Of(from).ShouldBe(ReturnAddress.Overview);

    [Fact]
    public void WhateverTheInput_TheResultIsAPageOfTheApp()
    {
        string[] words =
        [
            "plans", "journal", "reports", "buckets", "entries/new", "allocate", "accounts/balances", "reconcile", "settings", "loans",
            "/", "//", "\\", ":", "https:", "%2f", "%5C", "..", "?", "#", "=", "&", "\n", "\0", " ", "example.org", "@", Plan,
        ];
        var texts = Gen.OneOf(Gen.String, Gen.Int[0, words.Length - 1].Select(index => words[index]).Array[0, 6].Select(parts => string.Concat(parts)));

        texts.Sample(from =>
        {
            var result = ReturnAddress.Of(from);

            var app = new Uri("https://app.invalid/base/");
            var target = new Uri(app, result);
            target.Host.ShouldBe(app.Host);
            target.AbsolutePath.ShouldStartWith(app.AbsolutePath);
            var path = result.Split('?', 2)[0];
            (ReturnAddress.Pages.Contains(path, StringComparer.OrdinalIgnoreCase)
                || (path.StartsWith("plans/", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(path["plans/".Length..], out _))).ShouldBeTrue(result);
            if (result.Length > 0)
            {
                result.ShouldBe(from);
            }
        });
    }

    [Theory]
    [InlineData("reconcile?asOf=2027-01-02", "reconcile?asOf=2027-01-02")]
    [InlineData("reconcile", "reconcile")]
    [InlineData("buckets?tab=accounts", "buckets?tab=accounts")]
    [InlineData("buckets", "buckets?tab=accounts")]
    [InlineData("journal", "buckets?tab=accounts")]
    [InlineData("", "buckets?tab=accounts")]
    [InlineData(null, "buckets?tab=accounts")]
    [InlineData("//example.org", "buckets?tab=accounts")]
    public void RecordBalances_ReturnsOnlyToAccountsOrReconcile(string? from, string expected) =>
        ReturnAddress.OfBalances(from).ShouldBe(expected);
}
