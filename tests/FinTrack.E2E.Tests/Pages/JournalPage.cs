using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>The Journal screen as a wide window shows it: a table, filtered and read a page at a time.</summary>
internal sealed class JournalPage(IPage page) : Screen(page)
{
    public Task OpenJournalAsync() => OpenAsync("Journal");

    /// <summary>The bucket filter; its value is the chosen bucket's name.</summary>
    public ILocator BucketFilter => Select("Bucket");

    public ILocator DefinitionsSwitch => Page.GetByRole(AriaRole.Switch, new() { Name = "Show entries that move no money", Exact = true });

    public ILocator LoadMore => Button("Load more");

    /// <summary>The entries shown, without the table's head.</summary>
    public ILocator Entries => Page.GetByRole(AriaRole.Table).GetByRole(AriaRole.Row).Filter(new() { Has = Page.GetByRole(AriaRole.Cell) });

    /// <summary>"Load more" until it is gone, at most <paramref name="limit"/> times.</summary>
    public async Task LoadAllAsync(int limit = 10)
    {
        for (var click = 0; click < limit && await LoadMore.CountAsync() > 0; click++)
        {
            var before = await Entries.CountAsync();
            await LoadMore.ClickAsync();
            await Expect(Entries).Not.ToHaveCountAsync(before);
        }

        await Expect(LoadMore).ToHaveCountAsync(0);
    }

    /// <summary>Date, type and amount of every entry shown, as "date | type | amount" with plain spaces.</summary>
    public async Task<IReadOnlyList<string>> ReadAsync()
    {
        var rows = await Entries.EvaluateAllAsync<string[]>(
            @"rows => rows.map(row => [row.cells[0].innerText, row.cells[1].innerText.split('\n')[0], row.cells[2].innerText]
                .map(text => text.replace(/\s+/g, ' ').trim()).join(' | '))");
        return rows;
    }
}
