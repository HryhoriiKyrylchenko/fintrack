using System.Text.RegularExpressions;
using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>Getting around the app.</summary>
public sealed partial class BehaviourTests
{
    [Fact(Explicit = true)]
    public async Task OnAPhone_EveryLabelOfTheBottomBarCanBeTapped_AfterMoreWasOpenedAndClosed()
    {
        await Page.SetViewportSizeAsync(360, 740);
        await OpenAppAsync();
        var screen = new Screen(Page);
        var bar = Page.GetByRole(AriaRole.Navigation, new() { Name = "Main navigation" })
            .Filter(new() { Has = Page.GetByRole(AriaRole.Button, new() { Name = "More", Exact = true }) });
        var more = bar.GetByRole(AriaRole.Button, new() { Name = "More", Exact = true });

        await more.ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Navigation, new() { Name = "More pages" })).ToBeVisibleAsync();
        await AnimationsEndedAsync();
        // A tap above the sheet closes it.
        await Page.Mouse.ClickAsync(180, 100);
        await Expect(more).ToHaveAttributeAsync("aria-expanded", "false");
        await AnimationsEndedAsync();

        // Overview last: the app starts there.
        foreach (var (label, address) in new[] { ("Plans", "plans"), ("Journal", "journal"), ("Reports", "reports"), ("Overview", "") })
        {
            await TapAsync(bar.GetByRole(AriaRole.Link, new() { Name = label, Exact = true }).GetByText(label, new() { Exact = true }));
            // A page may add its own filters to the address (Reports names the month).
            await Expect(Page).ToHaveURLAsync(new Regex($@"^{Regex.Escape(new Uri(App.WebAddress, address).ToString())}(\?|$)"));
            await Expect(screen.Heading(label)).ToBeVisibleAsync();
        }

        await TapAsync(more.GetByText("More", new() { Exact = true }));
        await Expect(more).ToHaveAttributeAsync("aria-expanded", "true");
    }

    // A click of the mouse where the lower half of the text is, so that whatever lies over it gets the tap. Clicking the element would
    // first aim at a point of it that is free.
    private async Task TapAsync(ILocator text)
    {
        await Expect(text).ToBeVisibleAsync();
        var box = await text.BoundingBoxAsync();
        box.ShouldNotBeNull();
        await Page.Mouse.ClickAsync(box.X + (box.Width / 2), box.Y + (box.Height * 0.75f));
    }
}
