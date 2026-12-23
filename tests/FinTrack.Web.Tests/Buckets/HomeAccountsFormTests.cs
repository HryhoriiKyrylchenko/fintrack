using System.Net;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Api;
using FinTrack.Web.Buckets;
using static FinTrack.Web.Tests.Accounts.AccountTestSupport;

namespace FinTrack.Web.Tests.Buckets;

/// <summary>The "Home accounts" dialog offers the active accounts of the bucket's currency and sends the whole set.</summary>
public class HomeAccountsFormTests
{
    private static BucketDto Bucket(params Guid[] home) =>
        new(Guid.CreateVersion7(), "Cushion", Currency.Pln, BucketKind.Savings, null, BucketStatus.Active, BucketSystemRole.None) { HomeAccountIds = home };

    [Fact]
    public void OnlyActiveAccountsInTheBucketsCurrency_AreOffered_InTheApisOrder()
    {
        var main = Account("Main");
        var euro = Account("Euro", Currency.Eur);
        var old = Account("Old", status: AccountStatus.Archived);
        var cash = Account("Cash", kind: AccountKind.Cash);

        var form = new HomeAccountsForm(Bucket(), [main, euro, old, cash]);

        form.Choices.ShouldBe([main, cash]);
        form.ArchivedHomes.ShouldBeEmpty();
    }

    [Fact]
    public void TheCurrentHomeAccounts_AreSelected_AndAnUnchangedFormCannotBeSaved()
    {
        var main = Account("Main");
        var cash = Account("Cash");

        var form = new HomeAccountsForm(Bucket(cash.Id), [main, cash]);

        form.IsSelected(cash.Id).ShouldBeTrue();
        form.IsSelected(main.Id).ShouldBeFalse();
        form.CanSubmit.ShouldBeFalse();

        form.Select(main.Id, true);
        form.CanSubmit.ShouldBeTrue();
        form.ToRequest().AccountIds.ShouldBe([main.Id, cash.Id]);

        form.Select(main.Id, false);
        form.CanSubmit.ShouldBeFalse();
    }

    [Fact]
    public void AnEmptySelection_ClearsTheHomeAccounts()
    {
        var main = Account("Main");
        var form = new HomeAccountsForm(Bucket(main.Id), [main]);

        form.Select(main.Id, false);

        form.CanSubmit.ShouldBeTrue();
        form.ToRequest().AccountIds.ShouldBeEmpty();
    }

    [Fact]
    public void AnAccountThatIsNotOffered_CannotBeSelected()
    {
        var euro = Account("Euro", Currency.Eur);
        var form = new HomeAccountsForm(Bucket(), [euro]);

        form.Select(euro.Id, true);

        form.IsSelected(euro.Id).ShouldBeFalse();
        form.ToRequest().AccountIds.ShouldBeEmpty();
    }

    [Fact]
    public void AtMostTenAccounts_CanBeSelected()
    {
        var accounts = Enumerable.Range(1, 11).Select(number => Account("Account " + number)).ToList();
        var form = new HomeAccountsForm(Bucket(), accounts);

        foreach (var account in accounts.Take(9))
        {
            form.Select(account.Id, true);
        }

        form.IsFull.ShouldBeFalse();
        form.CanSelect(accounts[10].Id).ShouldBeTrue();

        form.Select(accounts[9].Id, true);
        form.IsFull.ShouldBeTrue();
        form.CanSelect(accounts[10].Id).ShouldBeFalse();
        form.CanSelect(accounts[9].Id).ShouldBeTrue();

        form.Select(accounts[10].Id, true);
        form.IsSelected(accounts[10].Id).ShouldBeFalse();
        form.ToRequest().AccountIds.Count.ShouldBe(10);
    }

    [Fact]
    public void AnArchivedHomeAccount_IsListedApart_AndSavingRemovesIt()
    {
        var main = Account("Main");
        var old = Account("Old", status: AccountStatus.Archived);

        var form = new HomeAccountsForm(Bucket(main.Id, old.Id), [main, old]);

        form.Choices.ShouldBe([main]);
        form.ArchivedHomes.ShouldBe([old]);
        form.CanSubmit.ShouldBeTrue();
        form.ToRequest().AccountIds.ShouldBe([main.Id]);
    }

    [Fact]
    public void WithoutActiveAccountsInTheCurrency_ThereIsNothingToChoose_AndNothingToSave()
    {
        var form = new HomeAccountsForm(Bucket(), [Account("Euro", Currency.Eur)]);

        form.Choices.ShouldBeEmpty();
        form.CanSubmit.ShouldBeFalse();
    }

    [Fact]
    public async Task Send_PostsTheSelection_ToTheBucketsHomeAccountsRoute()
    {
        var main = Account("Main");
        var bucket = Bucket();
        var form = new HomeAccountsForm(bucket, [main]);
        form.Select(main.Id, true);
        List<(HttpMethod Method, string Uri, string? Body)> sent = [];

        var result = await form.SendAsync(new BucketsClient(RecordingApi(sent)), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/buckets/" + bucket.Id.ToString("D") + "/home-accounts",
            "{\"accountIds\":[\"" + main.Id.ToString("D") + "\"]}"));
    }

    [Fact]
    public async Task AFailedSelectionChangedBack_IsStillSent_UntilItSucceeds()
    {
        // The answer of a failed call may have been lost after the write, so the saved set is unknown.
        var main = Account("Main");
        var cash = Account("Cash");
        var bucket = Bucket(main.Id);
        var form = new HomeAccountsForm(bucket, [main, cash]);
        form.SentAnything.ShouldBeFalse();
        form.Select(cash.Id, true);
        using var handler = new RefusingHandler { Refuse = true };
        var client = new BucketsClient(new ApiClient(new HttpClient(handler) { BaseAddress = new Uri(Base) }));

        (await form.SendAsync(client, TestContext.Current.CancellationToken)).IsSuccess.ShouldBeFalse();
        form.SentAnything.ShouldBeTrue();
        form.Select(cash.Id, false);
        form.CanSubmit.ShouldBeTrue();

        handler.Refuse = false;
        (await form.SendAsync(client, TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();

        handler.Bodies[^1].ShouldBe("{\"accountIds\":[\"" + main.Id.ToString("D") + "\"]}");
        form.CanSubmit.ShouldBeFalse();
    }

    [Theory]
    [InlineData(BucketKind.Savings, BucketSystemRole.None, BucketStatus.Active, true)]
    [InlineData(BucketKind.Savings, BucketSystemRole.Unallocated, BucketStatus.Active, true)]
    [InlineData(BucketKind.Investment, BucketSystemRole.None, BucketStatus.Active, false)]
    [InlineData(BucketKind.Savings, BucketSystemRole.None, BucketStatus.Archived, false)]
    public void HomeAccounts_AreOfferedForActiveSavingsBucketsAndUnallocated(BucketKind kind, BucketSystemRole role, BucketStatus status, bool offered)
    {
        var bucket = new BucketDto(Guid.CreateVersion7(), null, Currency.Pln, kind, null, status, role);

        new BucketRow(bucket).CanSetHomeAccounts.ShouldBe(offered);
    }

    private sealed class RefusingHandler : HttpMessageHandler
    {
        public bool Refuse { get; set; }

        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(Refuse ? HttpStatusCode.InternalServerError : HttpStatusCode.NoContent);
        }
    }
}
