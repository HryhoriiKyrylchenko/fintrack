using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FinTrack.E2E.Tests.Pages;

/// <summary>The Loans list and "Allocate a payment", which "Repay all loans" opens.</summary>
internal sealed class LoansPage(IPage page) : Screen(page)
{
    public Task OpenLoansAsync() => OpenAsync("Loans");

    /// <summary>The loan borrowed on <paramref name="date"/>: loan, borrowed, repaid, still owed, actions.</summary>
    public ILocator LoanRow(string date) => Rows($"Borrowed on {date}");

    public ILocator RepayAll(string bucket) => Page.GetByRole(AriaRole.Link, new() { NameRegex = new($"^Repay all loans of {bucket},") });

    /// <summary>Fills the payment's amount and asks for the proposal of the lines as they are.</summary>
    public async Task PreviewAsync(string amountField, string amount)
    {
        await TextBox(amountField).FillAsync(amount);
        await Button("Preview").ClickAsync();
        await Expect(Heading("Proposed split")).ToBeVisibleAsync();
    }

    /// <summary>From the proposal through the summary to the save.</summary>
    public async Task ConfirmSplitAsync()
    {
        await Button("Review the summary").ClickAsync();
        await Expect(Heading("Check before saving")).ToBeVisibleAsync();
        await Button("Confirm and save").ClickAsync();
        await SavedAsync("Payment split and saved");
    }
}
