using FinTrack.E2E.Tests.Pages;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>What happens around a write: an open dialog, two clicks, a lost answer.</summary>
public sealed partial class BehaviourTests
{
    // The dialog is "New bucket" (BucketDialog), and the refusal is the Api's own: the name is taken.
    [Fact(Explicit = true)]
    public async Task ADialogStaysOpenWhileItSaves_ShowsTheRefusal_AndThenClosesOnEscape()
    {
        await OpenAppAsync();
        var taken = await Seed.BucketAsync("Taken");
        var buckets = new BucketsPage(Page);
        await buckets.OpenBucketsAsync();
        var dialog = buckets.Dialog("New bucket");

        // While nothing is being saved a click outside closes it, so the click below does reach the backdrop.
        await buckets.Button("New bucket").ClickAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await ClickOutsideAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await buckets.Button("New bucket").ClickAsync();
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Name", Exact = true }).FillAsync(taken.Name);
        await using var held = await Interception.HoldAsync(Page, "buckets");
        var create = dialog.GetByRole(AriaRole.Button, new() { Name = "Create", Exact = true });
        await create.ClickAsync();
        (await held.ReachedAsync()).ShouldBe(422);
        await Expect(create).ToBeDisabledAsync();

        await PressEscapeInAsync(dialog);
        await ClickOutsideAsync();
        await SettleAsync();

        held.Released.ShouldBeFalse();
        await Expect(create).ToBeDisabledAsync();
        await Expect(dialog).ToBeVisibleAsync();

        held.Release();
        await Expect(dialog.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Another bucket already has this name. Choose a different name.");

        await PressEscapeInAsync(dialog);
        await Expect(dialog).ToBeHiddenAsync();
    }

    [Fact(Explicit = true)]
    public async Task TwoQuickClicksOnConfirmAndSave_WriteOneEntry()
    {
        var bucket = await Seed.BucketAsync("Double");
        await OpenAppAsync();
        var form = await ReviewDepositAsync(bucket, "123,45");
        var posts = new List<IRequest>();
        Page.Request += (_, request) =>
        {
            if (request.Method == "POST" && new Uri(request.Url).AbsolutePath == "/api/v1/journal/deposits")
            {
                posts.Add(request);
            }
        };

        await form.Button("Confirm and save").DblClickAsync();

        await Expect(Page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Deposit saved:" }).First).ToBeVisibleAsync();
        var entry = (await Seed.JournalAsync(bucket)).ShouldHaveSingleItem();
        entry.Type.ShouldBe("Deposit");
        entry.Amount.ShouldBe(123.45m);
        // The first click disables the button, so the second sends nothing. The entry alone would not show a broken guard: both requests
        // would carry the form's one ID, and the Api writes that once.
        posts.ShouldHaveSingleItem();
    }

    [Fact(Explicit = true)]
    public async Task ALostAnswer_IsSaid_AndTryingAgainLeavesOneEntry()
    {
        var bucket = await Seed.BucketAsync("Lost");
        await OpenAppAsync();
        var form = await ReviewDepositAsync(bucket, "234,56");
        await using var lost = await Interception.LoseFirstAnswerAsync(Page, "journal/deposits");

        await form.Button("Confirm and save").ClickAsync();

        (await lost.ReachedAsync()).ShouldBe(204);
        await Expect(Alert("The server cannot be reached.")).ToContainTextAsync(
            "The entry may be saved already. Select \"Back\", then review and save it again without changes: it is not saved twice.");
        var written = (await Seed.JournalAsync(bucket)).ShouldHaveSingleItem();

        // The page offers no second "Confirm and save" after a failure: back to the form, which keeps what was typed, and review again.
        await Expect(form.Button("Confirm and save")).ToBeDisabledAsync();
        await form.Button("Back").ClickAsync();
        await form.SaveAsync("Deposit saved:");

        lost.Count.ShouldBe(2);
        (await Seed.JournalAsync(bucket)).ShouldHaveSingleItem().ShouldBe(written);
    }

    // A corner of the window, beside any dialog.
    private Task ClickOutsideAsync() => Page.Mouse.ClickAsync(10, 10);

    // A dialog listens for keys only while the focus is inside it, and its fields and buttons are disabled while it saves: a click on its
    // title puts the focus there, so that Escape reaches the dialog.
    private async Task PressEscapeInAsync(ILocator dialog)
    {
        await dialog.GetByRole(AriaRole.Heading).First.ClickAsync();
        (await dialog.EvaluateAsync<bool>("element => element.contains(document.activeElement)")).ShouldBeTrue("the focus is inside the dialog");
        await Page.Keyboard.PressAsync("Escape");
    }
}
