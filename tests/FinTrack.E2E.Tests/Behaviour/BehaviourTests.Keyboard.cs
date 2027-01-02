using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>Without a mouse.</summary>
public sealed partial class BehaviourTests
{
    // Keys only after the page has loaded. The deposit is a page; the dialogs on the way are the date picker's popup and "Reverse".
    [Fact(Explicit = true)]
    public async Task ADepositByKeyboardAlone_IsSaved_AndTheFocusIsBackOnThePageAfterEachDialog()
    {
        var bucket = await Seed.BucketAsync("Keys");
        await Seed.OpeningBalanceAsync(bucket, 700m);
        await OpenAppAsync();
        var form = new EntryForm(Page);
        var journal = new JournalPage(Page);

        await Page.TabToAsync(form.Link("Add entry"));
        await Page.Keyboard.PressAsync("Enter");
        await Expect(form.Heading("Add entry")).ToBeFocusedAsync();

        await Page.TabToAsync(form.Select("Bucket"));
        await Page.Keyboard.PressAsync("Enter");
        await Expect(form.Select("Bucket")).ToHaveAttributeAsync("aria-expanded", "true");
        await Page.ArrowDownToAsync(form.Select("Bucket"), bucket.Option);
        await Page.Keyboard.PressAsync("Enter");
        await Expect(form.Select("Bucket")).ToHaveAttributeAsync("aria-expanded", "false");

        await Page.Keyboard.PressAsync("Tab");
        await Expect(form.TextBox("Amount in PLN")).ToBeFocusedAsync();
        await Page.Keyboard.TypeAsync("12,34");

        await Page.Keyboard.PressAsync("Tab");
        await Expect(form.Select("Date")).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Expect(form.Dialog("Date")).ToBeVisibleAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(form.Dialog("Date")).ToBeHiddenAsync();
        await Expect(form.Select("Date")).ToBeFocusedAsync();

        await Page.TabToAsync(form.Button("Review"));
        await Page.Keyboard.PressAsync("Enter");
        // The pressed button is gone, so the heading takes the focus; the next Tab goes on in the form.
        await Expect(form.Heading("Check before saving")).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Tab");
        await Expect(form.Button("Back")).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Tab");
        await Expect(form.Button("Confirm and add another")).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Tab");
        await Expect(form.Button("Confirm and save")).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Shift+Tab");
        await Page.Keyboard.PressAsync("Enter");
        await Expect(Page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Deposit saved:" })).ToBeVisibleAsync();
        // The same after a save that keeps the form: the form starts again under its heading, from where Tab goes to the form's first field.
        await Expect(form.Heading("Add entry")).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Tab");
        await Expect(form.Select("What happened")).ToBeFocusedAsync();

        // A real dialog: it takes the focus and gives it back to the button that opened it.
        await Page.TabToAsync(form.Navigation("Journal"));
        await Page.Keyboard.PressAsync("Enter");
        await Expect(journal.Heading("Journal")).ToBeFocusedAsync();
        await Page.TabToAsync(journal.BucketFilter);
        await Page.Keyboard.PressAsync("Enter");
        await Expect(journal.BucketFilter).ToHaveAttributeAsync("aria-expanded", "true");
        await Page.ArrowDownToAsync(journal.BucketFilter, bucket.Name);
        await Page.Keyboard.PressAsync("Enter");
        // The deposit above the opening balance.
        await Expect(journal.Entries).ToHaveCountAsync(2);
        await Expect(journal.Entries.First).ToContainTextAsync("+12,34 PLN");
        var reverse = journal.Entries.First.GetByRole(AriaRole.Button);
        var next = journal.Entries.Nth(1).GetByRole(AriaRole.Button);

        await Page.TabToAsync(reverse);
        await Page.Keyboard.PressAsync("Enter");
        var dialog = Page.GetByRole(AriaRole.Dialog);
        await Expect(dialog).ToBeVisibleAsync();
        await Page.WaitForFunctionAsync("() => document.activeElement.closest('[role=dialog]') !== null");
        await Page.Keyboard.PressAsync("Escape");

        await Expect(dialog).ToBeHiddenAsync();
        await Expect(reverse).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Tab");
        await Expect(next).ToBeFocusedAsync();

        (await Seed.JournalAsync(bucket)).Select(entry => (entry.Type, entry.Amount)).ShouldBe([("Deposit", 12.34m), ("OpeningBalance", 700m)]);
    }
}
