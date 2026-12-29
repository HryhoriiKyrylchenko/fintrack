using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>Getting around with keys only: nothing here clicks, fills or sets the focus itself.</summary>
internal static class Keyboard
{
    /// <summary>Presses Tab until <paramref name="target"/> has the focus, at most <paramref name="limit"/> times.</summary>
    public static async Task TabToAsync(this IPage page, ILocator target, int limit = 60)
    {
        await Expect(target).ToBeVisibleAsync();
        for (var press = 0; press < limit; press++)
        {
            await page.Keyboard.PressAsync("Tab");
            if (await target.EvaluateAsync<bool>("element => element === document.activeElement"))
            {
                return;
            }
        }

        throw new InvalidOperationException($"{target} did not get the focus after {limit} presses of Tab.");
    }

    /// <summary>
    /// In a list that has the focus and is open, presses the down arrow until the field reads <paramref name="value"/>, at most
    /// <paramref name="limit"/> times.
    /// </summary>
    public static async Task ArrowDownToAsync(this IPage page, ILocator field, string value, int limit = 200)
    {
        for (var press = 0; press < limit; press++)
        {
            var before = await field.InputValueAsync();
            if (before == value)
            {
                return;
            }

            await page.Keyboard.PressAsync("ArrowDown");
            await Expect(field).Not.ToHaveValueAsync(before);
        }

        throw new InvalidOperationException($"The list has no \"{value}\" within {limit} options.");
    }
}
