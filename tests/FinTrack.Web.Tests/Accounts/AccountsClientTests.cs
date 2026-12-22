using FinTrack.Accounts.Contracts.V1;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Accounts;
using static FinTrack.Web.Tests.Accounts.AccountTestSupport;

namespace FinTrack.Web.Tests.Accounts;

/// <summary>The account calls go to the Api's routes (plan 2 step 3) with the contract's bodies.</summary>
public class AccountsClientTests
{
    private const string IdText = "0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b";
    private const string LineIdText = "0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2c";
    private const string GroupIdText = "0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2d";
    private static readonly Guid Id = Guid.Parse(IdText);

    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private AccountsClient Client(string? answer = null) => new(RecordingApi(sent, answer));

    [Theory]
    [InlineData(false, Base + "v1/accounts")]
    [InlineData(true, Base + "v1/accounts?includeArchived=true")]
    public async Task List_AsksForArchivedAccountsOnlyWhenWanted(bool includeArchived, string expected)
    {
        var client = Client("[{\"id\":\"" + IdText + "\",\"name\":\"Main\",\"currency\":\"PLN\",\"kind\":\"Bank\",\"status\":\"Active\","
            + "\"latestBalance\":{\"amount\":\"100.00\",\"currency\":\"PLN\"},\"latestBalanceOn\":\"2026-11-15\"}]");

        var result = await client.ListAsync(includeArchived, Cancellation);

        var account = result.Value!.ShouldHaveSingleItem();
        account.Name.ShouldBe("Main");
        account.LatestBalance.ShouldBe(Money.From(100m, Currency.Pln));
        account.LatestBalanceOn.ShouldBe(new DateOnly(2026, 11, 15));
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Get, expected, null));
    }

    [Fact]
    public async Task List_ReadsAnAccountWithoutABalance()
    {
        var client = Client("[{\"id\":\"" + IdText + "\",\"name\":\"Cash\",\"currency\":\"EUR\",\"kind\":\"Cash\",\"status\":\"Archived\",\"latestBalance\":null,\"latestBalanceOn\":null}]");

        var account = (await client.ListAsync(true, Cancellation)).Value!.ShouldHaveSingleItem();

        account.LatestBalance.ShouldBeNull();
        account.Kind.ShouldBe(AccountKind.Cash);
        account.Status.ShouldBe(AccountStatus.Archived);
    }

    [Fact]
    public async Task Create_PostsTheRequest()
    {
        await Client().CreateAsync(new CreateAccountRequest(Id, "Main", Currency.Pln, AccountKind.Bank), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/accounts",
            "{\"id\":\"" + IdText + "\",\"name\":\"Main\",\"currency\":\"PLN\",\"kind\":\"Bank\",\"purpose\":\"Savings\"}"));
    }

    [Fact]
    public async Task Create_WithASpendingPurpose_PostsIt()
    {
        await Client().CreateAsync(new CreateAccountRequest(Id, "Wallet", Currency.Pln, AccountKind.Cash, AccountPurpose.Spending), Cancellation);

        sent.ShouldHaveSingleItem().Body.ShouldNotBeNull().ShouldEndWith("\"kind\":\"Cash\",\"purpose\":\"Spending\"}");
    }

    [Fact]
    public async Task Rename_PostsTheNewName_ToTheAccount()
    {
        await Client().RenameAsync(Id, new RenameAccountRequest("Everyday"), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/accounts/" + IdText + "/rename", "{\"name\":\"Everyday\"}"));
    }

    [Fact]
    public async Task ArchiveAndUnarchive_PostWithoutABody()
    {
        await Client().ArchiveAsync(Id, Cancellation);
        await Client().UnarchiveAsync(Id, Cancellation);

        sent.Count.ShouldBe(2);
        sent[0].ShouldBe((HttpMethod.Post, Base + "v1/accounts/" + IdText + "/archive", null));
        sent[1].ShouldBe((HttpMethod.Post, Base + "v1/accounts/" + IdText + "/unarchive", null));
    }

    [Fact]
    public async Task BalanceHistory_AsksForTheAccountsBalances_AndReadsTheirReversals()
    {
        var reversalId = Guid.Parse(LineIdText);
        var client = Client("[{\"id\":\"" + IdText + "\",\"observedOn\":\"2026-11-15\",\"balance\":{\"amount\":\"100.00\",\"currency\":\"PLN\"},"
            + "\"recordedAt\":\"2026-11-15T09:30:00Z\",\"note\":\"Statement\",\"tags\":[],\"groupId\":\"" + GroupIdText + "\",\"source\":\"Manual\","
            + "\"externalId\":null,\"reversedBy\":\"" + LineIdText + "\"}]");

        var result = await client.BalanceHistoryAsync(Id, Cancellation);

        var observation = result.Value!.ShouldHaveSingleItem();
        observation.Id.ShouldBe(Id);
        observation.ObservedOn.ShouldBe(new DateOnly(2026, 11, 15));
        observation.Balance.ShouldBe(Money.From(100m, Currency.Pln));
        observation.Note.ShouldBe("Statement");
        observation.GroupId.ShouldBe(Guid.Parse(GroupIdText));
        observation.ReversedBy.ShouldBe(reversalId);
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Get, Base + "v1/accounts/" + IdText + "/balances", null));
    }

    [Fact]
    public async Task ReverseBalance_PostsTheRequest_ToTheAccountsReversalRoute()
    {
        await Client().ReverseBalanceAsync(new ReverseBalanceObservationRequest(Guid.Parse(LineIdText), Id, new DateOnly(2026, 11, 29), "Wrong day"), Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/accounts/balances/reversals",
            "{\"id\":\"" + LineIdText + "\",\"reversedEntryId\":\"" + IdText + "\",\"occurredOn\":\"2026-11-29\",\"note\":\"Wrong day\",\"tags\":null}"));
    }

    [Fact]
    public async Task RecordBalances_PostsTheLinesWithTheirIds_AndTheGroup()
    {
        var request = new RecordAccountBalancesRequest(
            new DateOnly(2026, 11, 29),
            [new AccountBalanceLineRequest(Guid.Parse(LineIdText), Id, Money.From(0m, Currency.Pln))],
            Guid.Parse(GroupIdText),
            "Statement");

        await Client().RecordBalancesAsync(request, Cancellation);

        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Post, Base + "v1/accounts/balances",
            "{\"occurredOn\":\"2026-11-29\",\"lines\":[{\"id\":\"" + LineIdText + "\",\"accountId\":\"" + IdText + "\",\"balance\":{\"amount\":\"0.00\",\"currency\":\"PLN\"}}],"
            + "\"groupId\":\"" + GroupIdText + "\",\"note\":\"Statement\",\"tags\":null}"));
    }
}
