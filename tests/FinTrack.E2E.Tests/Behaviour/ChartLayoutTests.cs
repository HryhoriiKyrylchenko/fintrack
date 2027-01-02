using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Pages;
using FinTrack.E2E.Tests.Scenario;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>
/// What a chart draws with extreme names and amounts (plan 2c E27). A class of its own, so its own database: the donut names the first
/// buckets only, and the others it puts together as "Other".
/// </summary>
public sealed partial class ChartLayoutTests(AppFixture app) : E2ETest(app)
{
    private DateOnly Today { get; set; }

    private Seed Seed => new(App.Api, Today);

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        Today = ScenarioMonths.DayInWarsaw(DateTimeOffset.UtcNow);
        await Seed.SettingsAsync();
    }

    // Sixty characters and an amount in the hundred millions: the name is cut, the amount never.
    [Fact(Explicit = true)]
    public async Task TheDonutsTooltip_StaysInsideTheWindow_CutsTheName_AndShowsTheWholeAmount()
    {
        var name = Seed.UniqueName(new string('W', 51));
        name.Length.ShouldBe(60);
        var large = await Seed.BucketAsync(name, exact: true);
        await Seed.OpeningBalanceAsync(large, 123_456_789m);
        var other = await Seed.BucketAsync("Second");
        await Seed.OpeningBalanceAsync(other, 100_000_000m);
        await Page.SetViewportSizeAsync(1280, 800);
        await Page.GotoAsync("reports?tab=allocation");
        var chart = Page.GetByRole(AriaRole.Img, new() { NameRegex = DonutName() });
        await Expect(chart).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });

        // The other tests of the class may have added buckets: every slice is hovered.
        var slices = chart.Locator("path.mud-chart-serie");
        await Expect(slices.Nth(1)).ToBeAttachedAsync();
        var seen = new List<string>();
        var count = await slices.CountAsync();
        var longNameShown = false;
        for (var index = 0; index < count; index++)
        {
            await slices.Nth(index).DispatchEventAsync("mouseover");
            var tooltip = Page.Locator(".fintrack-donut-tip__text");
            await Expect(tooltip).ToBeVisibleAsync();
            var box = (await tooltip.BoundingBoxAsync()).ShouldNotBeNull();
            box.X.ShouldBeGreaterThanOrEqualTo(0);
            (box.X + box.Width).ShouldBeLessThanOrEqualTo(1280);
            box.Y.ShouldBeGreaterThanOrEqualTo(0);

            var figures = tooltip.Locator(".fintrack-donut-tip__figures");
            (await figures.EvaluateAsync<bool>("element => element.scrollWidth <= element.clientWidth")).ShouldBeTrue("the amount is whole");
            var inside = (await figures.BoundingBoxAsync()).ShouldNotBeNull();
            (inside.X + inside.Width).ShouldBeLessThanOrEqualTo(box.X + box.Width);
            seen.Add(await figures.InnerTextAsync());

            var named = tooltip.Locator(".fintrack-donut-tip__name");
            if ((await named.InnerTextAsync()) == name)
            {
                longNameShown = true;
                (await named.EvaluateAsync<bool>("element => element.scrollWidth > element.clientWidth")).ShouldBeTrue("the long name is cut");
                (await named.EvaluateAsync<string>("element => getComputedStyle(element).textOverflow")).ShouldBe("ellipsis");
            }

            await slices.Nth(index).DispatchEventAsync("mouseout");
        }

        longNameShown.ShouldBeTrue("a slice's tooltip shows the long name");
        seen.ShouldContain(figure => Digits(figure).StartsWith("12345678900PLN", StringComparison.Ordinal));
        seen.ShouldContain(figure => Digits(figure).StartsWith("10000000000PLN", StringComparison.Ordinal));
        // The whole name is read in the legend.
        await Expect(Page.Locator(".mud-chart-legend-item").Filter(new() { HasText = name })).ToBeVisibleAsync();
    }

    [Theory(Explicit = true)]
    [InlineData("1y")]
    [InlineData("5y")]
    public async Task TheMonthLabels_DoNotCross_OnAPhone_WithAmountsInTheMillions(string period)
    {
        var bucket = await Seed.BucketAsync("Millions");
        for (var back = 11; back >= 0; back--)
        {
            await Seed.DepositAsync(bucket, 25_000_000m, Today.AddMonths(-back));
        }

        await Page.SetViewportSizeAsync(360, 780);
        await Page.GotoAsync($"reports?tab=bucket&bucket={bucket.Id}&period={period}");
        var chart = Page.GetByRole(AriaRole.Img).Filter(new() { Visible = true }).Filter(new() { Has = Page.Locator("text") }).First;
        await Expect(chart).ToBeVisibleAsync(new() { Timeout = Screen.FirstLoad });
        var texts = chart.Locator("text");
        await Expect(texts.Filter(new() { HasTextRegex = MonthLabel() }).First).ToBeVisibleAsync();
        await SettleAsync();

        var boxes = new List<(string Text, float Left, float Right)>();
        foreach (var label in await texts.Filter(new() { HasTextRegex = MonthLabel() }).AllAsync())
        {
            var box = (await label.BoundingBoxAsync()).ShouldNotBeNull();
            boxes.Add(((await label.TextContentAsync())!.Trim(), box.X, box.X + box.Width));
        }

        // The Y axis is in the millions.
        (await texts.AllTextContentsAsync()).ShouldContain(text => Digits(text).Length >= 9);
        var inOrder = boxes.OrderBy(box => box.Left).ToList();
        for (var index = 1; index < inOrder.Count; index++)
        {
            inOrder[index].Left.ShouldBeGreaterThan(inOrder[index - 1].Right, string.Join(" ", inOrder));
        }

        inOrder[^1].Right.ShouldBeLessThanOrEqualTo(360);
        boxes.Count.ShouldBeInRange(2, 4);
    }

    private static string Digits(string text) => string.Concat(text.Where(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c)));

    private Task SettleAsync() =>
        Page.EvaluateAsync("() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => setTimeout(done, 300))))");

    [GeneratedRegex("^Donut chart")]
    private static partial Regex DonutName();

    [GeneratedRegex(@"^\s*([A-Z][a-z]{2} \d{2}|Today)\s*$")]
    private static partial Regex MonthLabel();
}
