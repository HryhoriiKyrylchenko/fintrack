using System.Globalization;
using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Accounts;
using static FinTrack.Web.Tests.Accounts.AccountTestSupport;

namespace FinTrack.Web.Tests.Accounts;

/// <summary>
/// The "Record balances" form (plan 2 step 5): a blank line is not recorded and a zero is, at least one line, never a future day,
/// strict amounts in each account's currency, and IDs that stay the same through every check so a double submit writes once.
/// </summary>
public class RecordBalancesFormTests
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    private static readonly DateOnly Today = new(2026, 11, 29);

    private static readonly AccountDto Main = Account("Main", Currency.Pln, balance: 100m);
    private static readonly AccountDto Cash = Account("Cash", Currency.Pln, AccountKind.Cash);
    private static readonly AccountDto Euros = Account("Euros", Currency.Eur);
    private static readonly AccountDto Old = Account("Old", Currency.Pln, status: AccountStatus.Archived);

    private static RecordBalancesForm Form(DateOnly? day = null) => RecordBalancesForm.Create([Main, Old, Cash, Euros], Today, Polish, day);

    private static BalanceLine LineOf(RecordBalancesForm form, AccountDto account) => form.Lines.Single(line => line.Account.Id == account.Id);

    [Fact]
    public void OnlyActiveAccountsGetALine_InTheApisOrder()
    {
        Form().Lines.Select(line => line.Account).ShouldBe([Main, Cash, Euros]);
    }

    [Fact]
    public void TheDayIsTodayByDefault_AnyPastDayIsKept_AndALaterDayFallsBackToToday()
    {
        Form().OccurredOn.ShouldBe(Today);
        Form(new DateOnly(2026, 10, 31)).OccurredOn.ShouldBe(new DateOnly(2026, 10, 31));
        Form(Today).OccurredOn.ShouldBe(Today);
        Form(Today.AddDays(1)).OccurredOn.ShouldBe(Today);
    }

    [Fact]
    public void ABlankLineIsNotRecorded_AndAZeroIs()
    {
        var form = Form();
        LineOf(form, Main).Text = "250,50";
        LineOf(form, Cash).Text = "   ";
        LineOf(form, Euros).Text = "0";

        var draft = form.Check().Draft!;

        draft.Recorded.Select(balance => (balance.Account.Name, balance.Balance)).ShouldBe(
            [("Main", Money.From(250.50m, Currency.Pln)), ("Euros", Money.From(0m, Currency.Eur))]);
        draft.NotRecorded.ShouldBe([Cash]);
    }

    [Fact]
    public void WhenEveryLineIsBlank_NothingCanBeRecorded()
    {
        var check = Form().Check();

        check.Draft.ShouldBeNull();
        check.EmptyError!.Code.ShouldBe("input.balances_empty");
        check.LineErrors.ShouldBeEmpty();
    }

    [Fact]
    public void AWrongLine_IsNamedByItsAccount_AndIsNotAlsoCalledEmpty()
    {
        var form = Form();
        LineOf(form, Cash).Text = "12,345";

        var check = form.Check();

        check.Draft.ShouldBeNull();
        check.EmptyError.ShouldBeNull();
        check.LineErrors.Keys.ShouldBe([Cash.Id]);
        check.LineErrors[Cash.Id].Code.ShouldBe("money.too_many_decimals");
    }

    [Theory]
    [InlineData("abc", "input.amount_invalid")]
    [InlineData("12.50", "input.amount_invalid")]
    [InlineData("-5", "input.balance_negative")]
    [InlineData("\u22120,01", "input.balance_negative")]
    public void ABalanceThatIsNotAnAmountInTheLocale_OrIsBelowZero_IsRefused(string text, string code)
    {
        var form = Form();
        LineOf(form, Main).Text = text;

        form.Check().LineErrors[Main.Id].Code.ShouldBe(code);
    }

    [Fact]
    public void AGoodLine_DoesNotHideTheMistakeOfAnother()
    {
        var form = Form();
        LineOf(form, Main).Text = "10";
        LineOf(form, Euros).Text = "x";

        var check = form.Check();

        check.Draft.ShouldBeNull();
        check.LineErrors.Keys.ShouldBe([Euros.Id]);
    }

    [Fact]
    public void ADayAfterToday_IsRefusedWithTheServersCode()
    {
        var form = Form();
        LineOf(form, Main).Text = "10";
        form.OccurredOn = Today.AddDays(1);

        var check = form.Check();

        check.DateError!.Code.ShouldBe("entry.date_in_future");
        check.Draft.ShouldBeNull();
    }

    [Fact]
    public void ANoteThatBreaksTheRules_IsRefused_AndAnEmptyOneIsNoNote()
    {
        var form = Form();
        LineOf(form, Main).Text = "10";
        form.Note = " padded";

        form.Check().NoteError!.Code.ShouldBe("input.note_invalid");

        form.Note = "";
        form.Check().Draft!.Note.ShouldBeNull();

        form.Note = "Statement of 29 November";
        form.Check().Draft!.Note.ShouldBe("Statement of 29 November");
    }

    [Fact]
    public void TheIds_StayTheSameThroughEveryCheckAndRequest_SoADoubleSubmitWritesOnce()
    {
        var form = Form();
        LineOf(form, Main).Text = "10";
        LineOf(form, Cash).Text = "20";

        var first = form.Check().Draft!.ToRequest();
        LineOf(form, Main).Text = "10,00";
        var second = form.Check().Draft!.ToRequest();

        second.GroupId.ShouldBe(first.GroupId);
        second.Lines.Select(line => line.Id).ShouldBe(first.Lines.Select(line => line.Id));
        first.GroupId.ShouldNotBeNull().ShouldNotBe(Guid.Empty);
        first.Lines.Select(line => line.Id).Distinct().Count().ShouldBe(2);
        first.Lines.Select(line => line.Id).ShouldNotContain(first.GroupId!.Value);
        RecordBalancesForm.Create([Main, Cash], Today, Polish).GroupId.ShouldNotBe(form.GroupId);
    }

    [Fact]
    public void TheGroupIsSentAlso_WithOneLine()
    {
        var form = Form();
        LineOf(form, Euros).Text = "5";

        form.Check().Draft!.ToRequest().GroupId.ShouldBe(form.GroupId);
    }

    [Fact]
    public void TheRequest_CarriesTheDay_TheAccountsAndTheirBalancesInTheirCurrency()
    {
        var form = Form(new DateOnly(2026, 11, 20));
        LineOf(form, Main).Text = "1 234,50";
        LineOf(form, Euros).Text = "7";
        form.Note = "Statement";

        var request = form.Check().Draft!.ToRequest();

        request.OccurredOn.ShouldBe(new DateOnly(2026, 11, 20));
        request.Note.ShouldBe("Statement");
        request.Lines.Select(line => (line.AccountId, line.Balance)).ShouldBe(
            [(Main.Id, Money.From(1234.50m, Currency.Pln)), (Euros.Id, Money.From(7m, Currency.Eur))]);
        request.Lines[0].Id.ShouldBe(LineOf(form, Main).Id);
    }
}
