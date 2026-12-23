using System.Net;
using System.Text;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Accounts;
using FinTrack.Web.Api;
using static FinTrack.Web.Tests.Accounts.AccountTestSupport;

namespace FinTrack.Web.Tests.Accounts;

/// <summary>The account dialog sets the purpose, and editing sends only what changed (plan 2 C24, step 22).</summary>
public class AccountPurposeTests
{
    private readonly List<string> sent = [];
    private readonly HashSet<string> refused = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private AccountsClient Client() => new(new ApiClient(new HttpClient(new Handler(sent, refused)) { BaseAddress = new Uri(Base) }));

    [Fact]
    public void ANewAccount_IsForSavingsUnlessToldOtherwise()
    {
        var form = AccountFormModel.ForCreate(Currency.Pln);
        form.Name = "Wallet";

        form.ToCreateRequest().Purpose.ShouldBe(AccountPurpose.Savings);
        form.Purpose = AccountPurpose.Spending;
        form.ToCreateRequest().Purpose.ShouldBe(AccountPurpose.Spending);
    }

    [Fact]
    public void AnEdit_StartsOnTheAccountsPurpose_AndAPurposeChangeAloneCanBeSent()
    {
        var form = AccountFormModel.ForEdit(Account("Cash") with { Purpose = AccountPurpose.Spending });

        form.Purpose.ShouldBe(AccountPurpose.Spending);
        form.CanSubmit.ShouldBeFalse();

        form.Purpose = AccountPurpose.Savings;
        form.CanSubmit.ShouldBeTrue();
    }

    [Fact]
    public async Task ChangingOnlyTheName_SendsOnlyTheRename()
    {
        var account = Account("Main");
        var form = AccountFormModel.ForEdit(account);
        form.Name = "Everyday";

        (await form.SaveAsync(Client(), Cancellation)).IsSuccess.ShouldBeTrue();

        sent.ShouldBe([$"accounts/{account.Id:D}/rename {{\"name\":\"Everyday\"}}"]);
    }

    [Fact]
    public async Task ChangingOnlyThePurpose_SendsOnlyThePurpose()
    {
        var account = Account("Main");
        var form = AccountFormModel.ForEdit(account);
        form.Purpose = AccountPurpose.Spending;

        (await form.SaveAsync(Client(), Cancellation)).IsSuccess.ShouldBeTrue();

        sent.ShouldBe([$"accounts/{account.Id:D}/purpose {{\"purpose\":\"Spending\"}}"]);
        form.NameSavedWithoutPurpose.ShouldBeFalse();
    }

    [Fact]
    public async Task ChangingBoth_SendsTheNameThenThePurpose()
    {
        var account = Account("Main");
        var form = AccountFormModel.ForEdit(account);
        form.Name = "Everyday";
        form.Purpose = AccountPurpose.Spending;

        (await form.SaveAsync(Client(), Cancellation)).IsSuccess.ShouldBeTrue();

        sent.Count.ShouldBe(2);
        sent[0].ShouldStartWith($"accounts/{account.Id:D}/rename ");
        sent[1].ShouldStartWith($"accounts/{account.Id:D}/purpose ");
    }

    [Fact]
    public async Task ARefusedName_SendsNoPurpose()
    {
        refused.Add("rename");
        var form = AccountFormModel.ForEdit(Account("Main"));
        form.Name = "Everyday";
        form.Purpose = AccountPurpose.Spending;

        var result = await form.SaveAsync(Client(), Cancellation);

        result.IsSuccess.ShouldBeFalse();
        sent.ShouldHaveSingleItem();
        form.NameSavedWithoutPurpose.ShouldBeFalse();
        form.SentAnything.ShouldBeTrue();
    }

    [Fact]
    public async Task APurposeRefusedAfterTheName_IsReported_AndARetrySendsOnlyThePurpose()
    {
        refused.Add("purpose");
        var account = Account("Main");
        var form = AccountFormModel.ForEdit(account);
        form.Name = "Everyday";
        form.Purpose = AccountPurpose.Spending;

        var result = await form.SaveAsync(Client(), Cancellation);

        result.IsSuccess.ShouldBeFalse();
        form.NameSavedWithoutPurpose.ShouldBeTrue();
        form.SavedName.ShouldBe("Everyday");
        form.CanSubmit.ShouldBeTrue();

        refused.Clear();
        sent.Clear();
        (await form.SaveAsync(Client(), Cancellation)).IsSuccess.ShouldBeTrue();
        sent.ShouldHaveSingleItem().ShouldStartWith($"accounts/{account.Id:D}/purpose ");
        form.NameSavedWithoutPurpose.ShouldBeFalse();
    }

    [Theory]
    [InlineData("rename")]
    [InlineData("purpose")]
    public async Task AFailedValueChangedBack_IsStillSent_UntilItSucceeds(string route)
    {
        // The answer of a failed call may have been lost after the write, so the saved value is unknown.
        refused.Add(route);
        var account = Account("Main");
        var form = AccountFormModel.ForEdit(account);
        if (route == "rename")
        {
            form.Name = "Everyday";
        }
        else
        {
            form.Purpose = AccountPurpose.Spending;
        }

        (await form.SaveAsync(Client(), Cancellation)).IsSuccess.ShouldBeFalse();
        form.Name = "Main";
        form.Purpose = AccountPurpose.Savings;
        form.CanSubmit.ShouldBeTrue();

        refused.Clear();
        sent.Clear();
        (await form.SaveAsync(Client(), Cancellation)).IsSuccess.ShouldBeTrue();

        sent.ShouldHaveSingleItem().ShouldStartWith($"accounts/{account.Id:D}/{route} ");
        form.CanSubmit.ShouldBeFalse();
    }

    [Fact]
    public async Task ANewAccount_IsSavedWithOneCreate()
    {
        var form = AccountFormModel.ForCreate(Currency.Pln);
        form.Name = "Wallet";
        form.Purpose = AccountPurpose.Spending;

        (await form.SaveAsync(Client(), Cancellation)).IsSuccess.ShouldBeTrue();

        sent.ShouldHaveSingleItem().ShouldStartWith("accounts {");
        sent[0].ShouldContain("\"purpose\":\"Spending\"");
    }

    [Fact]
    public void APurposeThatFailed_IsNotReportedAsUnchanged()
    {
        // The answer may have been lost after the write.
        Plans.PlanTestSupport.L["Accounts.PurposeNotSaved", "Everyday"].Value
            .ShouldBe("The name was saved as Everyday, but the change of purpose could not be confirmed.");
    }

    [Theory]
    [InlineData(AccountPurpose.Savings, "Accounts.Purpose.Savings", "Savings")]
    [InlineData(AccountPurpose.Spending, "Accounts.Purpose.Spending", "Spending")]
    public void ARow_NamesItsPurpose(AccountPurpose purpose, string key, string text)
    {
        var row = new AccountRow(Account("Main") with { Purpose = purpose });

        row.PurposeKey.ShouldBe(key);
        Plans.PlanTestSupport.L[key].Value.ShouldBe(text);
    }

    private sealed class Handler(List<string> sent, HashSet<string> refused) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.ToString()[(Base + "v1/").Length..];
            sent.Add(path + " " + await request.Content!.ReadAsStringAsync(cancellationToken));
            return refused.Any(route => path.EndsWith(route, StringComparison.Ordinal))
                ? new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
                {
                    Content = new StringContent("{\"code\":\"account.archived\"}", Encoding.UTF8, "application/problem+json"),
                }
                : new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
