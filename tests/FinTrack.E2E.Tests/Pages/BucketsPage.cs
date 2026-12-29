using FinTrack.E2E.Tests.Scenario;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>The Buckets screen with its two tabs, and the dialogs they open.</summary>
internal sealed class BucketsPage(IPage page) : Screen(page)
{
    public Task OpenBucketsAsync() => OpenAsync("Buckets");

    public async Task OpenAccountsAsync()
    {
        await OpenAsync("Buckets");
        await Page.GetByRole(AriaRole.Tab, new() { Name = "Accounts", Exact = true }).ClickAsync();
        await Expect(Button("New account")).ToBeVisibleAsync();
    }

    /// <summary>Creates a savings bucket. <paramref name="currency"/> is the option's text, or null to keep the proposed one.</summary>
    public async Task CreateBucketAsync(string name, string? currency = null)
    {
        // The empty list and the filled one name the button differently.
        await Page.GetByRole(AriaRole.Button, new() { NameRegex = new("^(New bucket|Create your first bucket)$") }).First.ClickAsync();
        var dialog = Dialog("New bucket");
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Name", Exact = true }).FillAsync(name);
        if (currency is not null)
        {
            await ChooseAsync("Currency", currency);
        }

        await dialog.GetByRole(AriaRole.Button, new() { Name = "Create", Exact = true }).ClickAsync();
        await SavedAsync($"Bucket {name} created.");
    }

    public async Task CreateAccountAsync(string name, string kind, string? currency = null)
    {
        await Button("New account").ClickAsync();
        var dialog = Dialog("New account");
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Name", Exact = true }).FillAsync(name);
        if (currency is not null)
        {
            await ChooseAsync("Currency", currency);
        }

        await ChooseAsync("Kind", kind);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Create", Exact = true }).ClickAsync();
        await SavedAsync($"Account {name} created");
    }

    public async Task ArchiveAccountAsync(string name)
    {
        await Button($"Archive {name}").ClickAsync();
        await Dialog($"Archive {name}?").GetByRole(AriaRole.Button, new() { Name = "Archive", Exact = true }).ClickAsync();
        await SavedAsync($"{name} archived");
    }

    /// <summary>Sets a limit and a goal month on a bucket that has neither.</summary>
    public async Task SetLimitAsync(string bucket, string limit, ScenarioMonth goal)
    {
        await OpenAsync("Buckets");
        await Button($"Set the limit of {bucket}").ClickAsync();
        var dialog = Dialog($"Set the limit of {bucket}");
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Limit", Exact = true }).FillAsync(limit);
        await dialog.GetByRole(AriaRole.Switch, new() { Name = "No goal date", Exact = true }).UncheckAsync();
        await PickMonthAsync("Goal date", goal);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Review", Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save changes", Exact = true }).ClickAsync();
        await SavedAsync($"Your changes to {bucket} are saved.");
    }

    public async Task SetPriorityAsync(string bucket, string priority)
    {
        await OpenAsync("Buckets");
        await Button($"Edit {bucket}").ClickAsync();
        var dialog = Dialog($"Edit {bucket}");
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Priority (optional)", Exact = true }).FillAsync(priority);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await SavedAsync($"{bucket} saved.");
    }

    /// <summary>Ticks <paramref name="accounts"/> as home accounts, on top of those ticked already.</summary>
    public async Task AddHomeAccountsAsync(string bucket, params string[] accounts)
    {
        await OpenAsync("Buckets");
        await Button($"Home accounts of {bucket}").ClickAsync();
        var dialog = Dialog($"Home accounts of {bucket}");
        foreach (var account in accounts)
        {
            await dialog.GetByRole(AriaRole.Checkbox, new() { Name = account, Exact = true }).CheckAsync();
        }

        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await SavedAsync($"Home accounts of {bucket} saved");
    }

    /// <summary>The data rows of the shown table, without its head.</summary>
    public ILocator DataRows => Page.GetByRole(AriaRole.Table).GetByRole(AriaRole.Row).Filter(new() { Has = Page.GetByRole(AriaRole.Cell) });
}
