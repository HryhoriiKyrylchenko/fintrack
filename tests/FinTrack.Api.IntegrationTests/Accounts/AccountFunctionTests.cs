using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Api.Accounts;
using FinTrack.Api.Budget;
using FinTrack.Api.Http;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace FinTrack.Api.IntegrationTests.Accounts;

/// <summary>
/// The account functions of plan 2 step 3 (<c>GET</c> and <c>POST /api/v1/accounts</c>, <c>/{id}/rename</c>, <c>/{id}/archive</c>,
/// <c>/{id}/unarchive</c>, <c>POST /api/v1/accounts/balances</c>), served by the Accounts context since step 17 (C22), and its two new
/// routes (<c>GET /api/v1/accounts/{id}/balances</c>, <c>POST /api/v1/accounts/balances/reversals</c>) through the Api's own container:
/// status codes and error codes, the bodies, routes and queries the Api cannot take, the account list's JSON and a recorded balance's JSON.
/// Budget's journal no longer holds balances. Each test is a new owner; the owner's time zone is UTC.
/// </summary>
public sealed class AccountFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_Is204_AndTheAccountIsListed_AsJson()
    {
        var id = Guid.CreateVersion7();

        (await CreateAsync(Body(id, "Main bank", "PLN", "Bank"))).ShouldBeOfType<NoContentResult>();

        var accounts = Accounts(await ListAsync());
        accounts.ShouldBe([new AccountDto(id, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Active, null, null)]);
        JsonSerializer.Serialize(accounts, FinTrackJson.Options).ShouldBe(
            "[{\"id\":\"" + id + "\",\"name\":\"Main bank\",\"currency\":\"PLN\",\"kind\":\"Bank\",\"status\":\"Active\",\"latestBalance\":null,\"latestBalanceOn\":null,\"purpose\":\"Savings\"}]");
    }

    [Fact]
    public async Task Create_WithAPurpose_Is204_AndTheAccountIsListedWithIt()
    {
        var id = Guid.CreateVersion7();

        (await CreateAsync($$"""{"id":"{{id}}","name":"Wallet","currency":"PLN","kind":"Cash","purpose":"Spending"}""")).ShouldBeOfType<NoContentResult>();

        var account = Accounts(await ListAsync()).ShouldHaveSingleItem();
        account.Purpose.ShouldBe(AccountPurpose.Spending);
        JsonSerializer.Serialize(account, FinTrackJson.Options).ShouldEndWith("\"purpose\":\"Spending\"}");
    }

    [Fact]
    public async Task RepeatedCreate_WithAnotherPurpose_Is409IdReused()
    {
        var id = Guid.CreateVersion7();
        var body = $$"""{"id":"{{id}}","name":"Wallet","currency":"PLN","kind":"Cash","purpose":"Spending"}""";
        await CreateAsync(body);

        (await CreateAsync(body)).ShouldBeOfType<NoContentResult>();
        Code(await CreateAsync(Body(id, "Wallet", "PLN", "Cash")), 409).ShouldBe("account.id_reused");
    }

    [Theory]
    [InlineData("Brokerage")]
    [InlineData("spending")]
    [InlineData("1")]
    public async Task Create_WithAnUnknownPurpose_Is400Unreadable(string purpose)
    {
        var json = $$"""{"id":"{{Guid.CreateVersion7()}}","name":"Wallet","currency":"PLN","kind":"Cash","purpose":{{(purpose == "1" ? purpose : "\"" + purpose + "\"")}}}""";

        var parameters = Parameters(await CreateAsync(json), 400);

        parameters["field"].ShouldBe("purpose");
        parameters["rule"].ShouldBe(RequestBody.UnreadableRule);
    }

    [Fact]
    public async Task SetPurpose_Is204_AndTheNewPurposeIsListed_AndTheSameOneChangesNothing()
    {
        var id = await CreateAccountAsync("Wallet", "PLN", "Cash");

        (await PurposeAsync(id.ToString(), """{"purpose":"Spending"}""")).ShouldBeOfType<NoContentResult>();
        (await PurposeAsync(id.ToString(), """{"purpose":"Spending"}""")).ShouldBeOfType<NoContentResult>();

        Accounts(await ListAsync()).ShouldHaveSingleItem().Purpose.ShouldBe(AccountPurpose.Spending);

        (await PurposeAsync(id.ToString(), """{"purpose":"Savings"}""")).ShouldBeOfType<NoContentResult>();
        Accounts(await ListAsync()).ShouldHaveSingleItem().Purpose.ShouldBe(AccountPurpose.Savings);
    }

    [Fact]
    public async Task SetPurpose_OfAnUnknownAccount_Is404_AndOfAnArchivedOne_Is422()
    {
        await SaveSettingsAsync();
        var id = await CreateAccountAsync("Wallet", "PLN", "Cash");
        (await ArchiveAsync(id.ToString())).ShouldBeOfType<NoContentResult>();

        Code(await PurposeAsync(Guid.CreateVersion7().ToString(), """{"purpose":"Spending"}"""), 404).ShouldBe("account.not_found");
        Code(await PurposeAsync(id.ToString(), """{"purpose":"Spending"}"""), 422).ShouldBe("account.archived");
    }

    [Theory]
    [InlineData("""{"purpose":"Brokerage"}""", "purpose")]
    [InlineData("""{"purpose":0}""", "purpose")]
    [InlineData("""{"purpose":"Spending","colour":"red"}""", "colour")]
    public async Task SetPurpose_WithInvalidInput_Is400ValidationFailed_AtTheField(string json, string field)
    {
        var parameters = Parameters(await PurposeAsync(Guid.CreateVersion7().ToString(), json), 400);

        parameters["field"].ShouldBe(field);
    }

    [Fact]
    public async Task SetPurpose_WithoutAPurpose_Is400ValidationFailed()
    {
        var problem = Problem(await PurposeAsync(Guid.CreateVersion7().ToString(), "{}"), 400);

        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("")]
    public async Task SetPurpose_WithAMalformedId_Is400RouteFormat(string id)
    {
        var parameters = Parameters(await PurposeAsync(id, """{"purpose":"Spending"}"""), 400);

        parameters["field"].ShouldBe("id");
        parameters["rule"].ShouldBe(RequestValues.RouteFormatRule);
    }

    [Fact]
    public async Task RepeatedCreate_Is204_AndOtherValuesAre409IdReused()
    {
        var id = Guid.CreateVersion7();
        await CreateAsync(Body(id, "Wallet", "EUR", "Cash"));

        (await CreateAsync(Body(id, "Wallet", "EUR", "Cash"))).ShouldBeOfType<NoContentResult>();
        Code(await CreateAsync(Body(id, "Wallet", "EUR", "Other")), 409).ShouldBe("account.id_reused");
    }

    [Fact]
    public async Task Create_WithAnIdThatIsNotVersion7_Is400IdInvalid() =>
        Code(await CreateAsync(Body(Guid.NewGuid(), "Wallet", "PLN", "Cash")), 400).ShouldBe(ErrorCodes.IdInvalid);

    [Fact]
    public async Task Create_WithATakenName_Is422NameTaken()
    {
        await CreateAsync(Body(Guid.CreateVersion7(), "Wallet", "PLN", "Cash"));

        Code(await CreateAsync(Body(Guid.CreateVersion7(), "WALLET", "EUR", "Cash")), 422).ShouldBe("account.name_taken");
    }

    [Theory]
    [InlineData("""{"id":"ID","name":" Wallet","currency":"PLN","kind":"Cash"}""", "name", "NoSurroundingWhiteSpace")]
    [InlineData("""{"id":"ID","name":"","currency":"PLN","kind":"Cash"}""", "name", "NotEmptyValidator")]
    [InlineData("""{"id":"ID","name":"Wallet","currency":"PLN","kind":"Brokerage"}""", "kind", RequestBody.UnreadableRule)]
    [InlineData("""{"id":"ID","name":"Wallet","currency":"PLN","kind":0}""", "kind", RequestBody.UnreadableRule)]
    [InlineData("""{"id":"ID","name":"Wallet","currency":"XYZ","kind":"Cash"}""", "currency", RequestBody.UnreadableRule)]
    [InlineData("""{"id":"ID","name":"Wallet","currency":"PLN","kind":"Cash","colour":"red"}""", "colour", RequestBody.UnreadableRule)]
    public async Task Create_WithInvalidInput_Is400ValidationFailed_AtTheField(string template, string field, string rule)
    {
        var parameters = Parameters(await CreateAsync(template.Replace("ID", Guid.CreateVersion7().ToString(), StringComparison.Ordinal)), 400);

        parameters["field"].ShouldBe(field);
        parameters["rule"].ShouldBe(rule);
    }

    [Fact]
    public async Task Rename_Is204_AndTheNewNameIsListed()
    {
        var id = Guid.CreateVersion7();
        await CreateAsync(Body(id, "Wallet", "PLN", "Cash"));

        (await RenameAsync(id.ToString(), """{"name":"Purse"}""")).ShouldBeOfType<NoContentResult>();

        Accounts(await ListAsync()).ShouldHaveSingleItem().Name.ShouldBe("Purse");
    }

    [Fact]
    public async Task Rename_OfAnUnknownAccount_Is404_AndWithABadName_Is400()
    {
        Code(await RenameAsync(Guid.CreateVersion7().ToString(), """{"name":"Purse"}"""), 404).ShouldBe("account.not_found");

        var parameters = Parameters(await RenameAsync(Guid.CreateVersion7().ToString(), """{"name":"Purse "}"""), 400);
        parameters["field"].ShouldBe("name");
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("0190a1b2c3d47e5f8a6b7c8d9e0f1a2b")]
    [InlineData("")]
    public async Task AMalformedId_Is400RouteFormat_ForEveryAccountRoute(string id)
    {
        foreach (var result in new[] { await RenameAsync(id, """{"name":"Purse"}"""), await ArchiveAsync(id), await UnarchiveAsync(id) })
        {
            var parameters = Parameters(result, 400);
            parameters["field"].ShouldBe("id");
            parameters["rule"].ShouldBe(RequestValues.RouteFormatRule);
        }
    }

    [Fact]
    public async Task Balances_Are204_AndTheLatestIsListed_WithItsDay_AmountsAsStrings()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        var wallet = await CreateAccountAsync("Wallet", "EUR", "Cash");

        (await BalancesAsync(Balances(Day(-3), (Guid.CreateVersion7(), bank, "1200", "PLN"), (Guid.CreateVersion7(), wallet, "40.5", "EUR"))))
            .ShouldBeOfType<NoContentResult>();
        (await BalancesAsync(Balances(Day(-1), (Guid.CreateVersion7(), bank, "980.25", "PLN")))).ShouldBeOfType<NoContentResult>();

        var accounts = Accounts(await ListAsync());
        accounts.Select(account => (account.Id, account.LatestBalance, account.LatestBalanceOn))
            .ShouldBe([(bank, (Money?)Money.From(980.25m, Currency.Pln), (DateOnly?)DateOnly.Parse(Day(-1), CultureInfo.InvariantCulture)),
                (wallet, Money.From(40.5m, Currency.Eur), DateOnly.Parse(Day(-3), CultureInfo.InvariantCulture))], ignoreOrder: true);
        var json = JsonSerializer.Serialize(accounts.Single(account => account.Id == wallet), FinTrackJson.Options);
        json.ShouldContain("\"latestBalance\":{\"amount\":\"40.50\",\"currency\":\"EUR\"},\"latestBalanceOn\":\"" + Day(-3) + "\"");
    }

    [Fact]
    public async Task Balances_RepeatedWithTheSameContent_Are204_AndWithOther_409IdReused()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        var line = Guid.CreateVersion7();

        (await BalancesAsync(Balances(Day(0), (line, bank, "10", "PLN")))).ShouldBeOfType<NoContentResult>();
        (await BalancesAsync(Balances(Day(0), (line, bank, "10.00", "PLN")))).ShouldBeOfType<NoContentResult>();
        Code(await BalancesAsync(Balances(Day(0), (line, bank, "11", "PLN"))), 409).ShouldBe("entry.id_reused");
    }

    [Fact]
    public async Task Balances_Refusals_HaveTheirStatusAndCode()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        var closed = await CreateAccountAsync("Old bank", "PLN", "Bank");
        (await ArchiveAsync(closed.ToString())).ShouldBeOfType<NoContentResult>();

        Code(await BalancesAsync(Balances(Day(0), (Guid.CreateVersion7(), Guid.CreateVersion7(), "1", "PLN"))), 404).ShouldBe("account.not_found");
        Code(await BalancesAsync(Balances(Day(0), (Guid.CreateVersion7(), closed, "0", "PLN"))), 422).ShouldBe("account.archived");
        Code(await BalancesAsync(Balances(Day(0), (Guid.CreateVersion7(), bank, "1", "EUR"))), 422).ShouldBe("account.currency_mismatch");
        Code(await BalancesAsync(Balances(Day(2), (Guid.CreateVersion7(), bank, "1", "PLN"))), 422).ShouldBe("entry.date_in_future");
    }

    [Fact]
    public async Task Balances_BeforeTheFirstRun_Are404SettingsNotFound()
    {
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");

        Code(await BalancesAsync(Balances(Day(0), (Guid.CreateVersion7(), bank, "1", "PLN"))), 404).ShouldBe("settings.not_found");
    }

    [Theory]
    [InlineData("""{"occurredOn":"DAY","lines":[]}""", "lines", "NotEmptyValidator")]
    [InlineData("""{"occurredOn":"DAY","lines":[{"id":"L1","accountId":"A1","balance":{"amount":"-1","currency":"PLN"}}]}""", "lines[0].balance", "NotNegative")]
    [InlineData("""{"occurredOn":"DAY","lines":[{"id":"L1","accountId":"A1","balance":{"amount":"1","currency":"PLN"}},{"id":"L2","accountId":"A2","balance":{"amount":"1","currency":"PLN"}}]}""", "groupId", "NotNullValidator")]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[{"id":"L1","accountId":"A1","balance":{"amount":"1","currency":"PLN"}},{"id":"L2","accountId":"A1","balance":{"amount":"1","currency":"PLN"}}]}""", "lines", "DistinctAccounts")]
    [InlineData("""{"groupId":"G","occurredOn":"DAY","lines":[{"id":"L1","accountId":"A1","balance":{"amount":"1","currency":"PLN"}},{"id":"L1","accountId":"A2","balance":{"amount":"1","currency":"PLN"}}]}""", "lines", "DistinctIds")]
    [InlineData("""{"occurredOn":"DAY","lines":[{"id":"L1","accountId":"A1","balance":{"amount":1,"currency":"PLN"}}]}""", "lines[0].balance", RequestBody.UnreadableRule)]
    [InlineData("""{"occurredOn":"DAY","lines":[{"id":"L1","accountId":"A1","balance":{"amount":"1.001","currency":"PLN"}}]}""", "lines[0].balance", RequestBody.UnreadableRule)]
    [InlineData("""{"occurredOn":"DAY","lines":[null]}""", "lines[0]", "NotNullValidator")]
    [InlineData("""{"occurredOn":"DAY","note":" Month end","lines":[{"id":"L1","accountId":"A1","balance":{"amount":"1","currency":"PLN"}}]}""", "note", "NoSurroundingWhiteSpace")]
    public async Task Balances_WithInvalidInput_Are400ValidationFailed_AtTheField(string template, string field, string rule)
    {
        var json = template
            .Replace("DAY", Day(0), StringComparison.Ordinal)
            .Replace("\"G\"", "\"" + Guid.CreateVersion7() + "\"", StringComparison.Ordinal)
            .Replace("L1", Guid.CreateVersion7().ToString(), StringComparison.Ordinal)
            .Replace("L2", Guid.CreateVersion7().ToString(), StringComparison.Ordinal)
            .Replace("A1", Guid.CreateVersion7().ToString(), StringComparison.Ordinal)
            .Replace("A2", Guid.CreateVersion7().ToString(), StringComparison.Ordinal);

        var parameters = Parameters(await BalancesAsync(json), 400);

        parameters["field"].ShouldBe(field);
        parameters["rule"].ShouldBe(rule);
    }

    [Fact]
    public async Task Archive_IsRefusedWhileTheBalanceIsNotZero_And204AfterAZero_ThenUnarchive204()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        await BalancesAsync(Balances(Day(-2), (Guid.CreateVersion7(), bank, "50", "PLN")));

        Code(await ArchiveAsync(bank.ToString()), 422).ShouldBe("account.not_empty");

        (await BalancesAsync(Balances(Day(0), (Guid.CreateVersion7(), bank, "0", "PLN")))).ShouldBeOfType<NoContentResult>();
        (await ArchiveAsync(bank.ToString())).ShouldBeOfType<NoContentResult>();
        (await ArchiveAsync(bank.ToString())).ShouldBeOfType<NoContentResult>();
        Accounts(await ListAsync()).ShouldBeEmpty();
        Accounts(await ListAsync("?includeArchived=true")).ShouldHaveSingleItem().Status.ShouldBe(AccountStatus.Archived);
        Code(await RenameAsync(bank.ToString(), """{"name":"Closed bank"}"""), 422).ShouldBe("account.archived");

        (await UnarchiveAsync(bank.ToString())).ShouldBeOfType<NoContentResult>();
        Accounts(await ListAsync()).ShouldHaveSingleItem().Status.ShouldBe(AccountStatus.Active);
    }

    [Fact]
    public async Task ArchiveAndUnarchive_OfAnUnknownAccount_Are404()
    {
        await SaveSettingsAsync();

        Code(await ArchiveAsync(Guid.CreateVersion7().ToString()), 404).ShouldBe("account.not_found");
        Code(await UnarchiveAsync(Guid.CreateVersion7().ToString()), 404).ShouldBe("account.not_found");
    }

    [Fact]
    public async Task Archive_BeforeTheFirstRun_Is404SettingsNotFound()
    {
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");

        Code(await ArchiveAsync(bank.ToString()), 404).ShouldBe("settings.not_found");
    }

    [Fact]
    public async Task Unarchive_WhileTheNameIsTaken_Is422NameTaken()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        await ArchiveAsync(bank.ToString());
        await CreateAccountAsync("MAIN BANK", "PLN", "Bank");

        Code(await UnarchiveAsync(bank.ToString()), 422).ShouldBe("account.name_taken");
    }

    [Theory]
    [InlineData("?includeArchived=yes")]
    [InlineData("?includeArchived=True")]
    public async Task List_WithAMalformedFlag_Is400QueryFormat(string query)
    {
        var parameters = Parameters(await ListAsync(query), 400);

        parameters["field"].ShouldBe("includeArchived");
        parameters["rule"].ShouldBe(RequestValues.QueryFormatRule);
    }

    [Fact]
    public async Task ARecordedBalance_IsInItsHistory_AsJson_AndBudgetsJournalHoldsNone()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        var line = Guid.CreateVersion7();
        var group = Guid.CreateVersion7();
        (await BalancesAsync($$$"""{"groupId":"{{{group}}}","occurredOn":"{{{Day(0)}}}","note":"Month end","tags":["review"],"lines":[{"id":"{{{line}}}","accountId":"{{{bank}}}","balance":{"amount":"0","currency":"PLN"}}]}"""))
            .ShouldBeOfType<NoContentResult>();

        Json(History(await HistoryAsync(bank.ToString())).ShouldHaveSingleItem()).ShouldBe(
            "{\"id\":\"" + line + "\",\"observedOn\":\"" + Day(0) + "\",\"balance\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"note\":\"Month end\",\"tags\":[\"review\"],"
            + "\"groupId\":\"" + group + "\",\"source\":\"Manual\",\"externalId\":null,\"reversedBy\":null}");
        (await JournalAsync()).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<JournalPageDto>().Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task History_IsNewestFirst_WithEachReversal_AndArchivedAccountsKeepTheirs()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        var older = Guid.CreateVersion7();
        var newer = Guid.CreateVersion7();
        await BalancesAsync(Balances(Day(-2), (older, bank, "50", "PLN")));
        await BalancesAsync(Balances(Day(-1), (newer, bank, "0", "PLN")));
        var reversal = Guid.CreateVersion7();
        (await ReverseAsync(Reversal(reversal, older, Day(0)))).ShouldBeOfType<NoContentResult>();
        (await ArchiveAsync(bank.ToString())).ShouldBeOfType<NoContentResult>();

        History(await HistoryAsync(bank.ToString())).Select(row => (row.Id, row.ReversedBy)).ShouldBe([(newer, (Guid?)null), (older, reversal)]);
    }

    [Fact]
    public async Task History_OfAnUnknownAccount_Is404AccountNotFound() =>
        Code(await HistoryAsync(Guid.CreateVersion7().ToString()), 404).ShouldBe("account.not_found");

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("0190a1b2c3d47e5f8a6b7c8d9e0f1a2b")]
    [InlineData("")]
    public async Task History_WithAMalformedId_Is400RouteFormat(string id)
    {
        var parameters = Parameters(await HistoryAsync(id), 400);

        parameters["field"].ShouldBe("id");
        parameters["rule"].ShouldBe(RequestValues.RouteFormatRule);
    }

    [Fact]
    public async Task Reverse_Is204_TheBalanceNoLongerCounts_AndARepeatIs204()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        await BalancesAsync(Balances(Day(-2), (first, bank, "40", "PLN")));
        await BalancesAsync(Balances(Day(-1), (second, bank, "75", "PLN")));
        var reversal = Guid.CreateVersion7();

        (await ReverseAsync(Reversal(reversal, second, Day(0), ""","note":"Typo","tags":["fix"]"""))).ShouldBeOfType<NoContentResult>();
        (await ReverseAsync(Reversal(reversal, second, Day(0), ""","note":"Typo","tags":["fix"]"""))).ShouldBeOfType<NoContentResult>();

        Accounts(await ListAsync()).ShouldHaveSingleItem().LatestBalance.ShouldBe(Money.From(40m, Currency.Pln));
        Code(await ReverseAsync(Reversal(reversal, second, Day(0))), 409).ShouldBe("entry.id_reused");
    }

    [Fact]
    public async Task Reverse_Refusals_HaveTheirStatusAndCode()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        var observed = Guid.CreateVersion7();
        await BalancesAsync(Balances(Day(-1), (observed, bank, "40", "PLN")));
        var reversal = Guid.CreateVersion7();

        Code(await ReverseAsync(Reversal(Guid.NewGuid(), observed, Day(0))), 400).ShouldBe(ErrorCodes.IdInvalid);
        Code(await ReverseAsync(Reversal(Guid.CreateVersion7(), Guid.CreateVersion7(), Day(0))), 404).ShouldBe("entry.not_found");
        Code(await ReverseAsync(Reversal(Guid.CreateVersion7(), observed, Day(2))), 422).ShouldBe("entry.date_in_future");
        (await ReverseAsync(Reversal(reversal, observed, Day(0)))).ShouldBeOfType<NoContentResult>();
        Code(await ReverseAsync(Reversal(Guid.CreateVersion7(), observed, Day(0))), 422).ShouldBe("entry.already_reversed");
        Code(await ReverseAsync(Reversal(Guid.CreateVersion7(), reversal, Day(0))), 422).ShouldBe("entry.not_reversible");
    }

    [Fact]
    public async Task Reverse_OfTheBalanceOfAnArchivedAccount_Is422AccountArchived()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        var zero = Guid.CreateVersion7();
        await BalancesAsync(Balances(Day(-1), (zero, bank, "0", "PLN")));
        (await ArchiveAsync(bank.ToString())).ShouldBeOfType<NoContentResult>();

        Code(await ReverseAsync(Reversal(Guid.CreateVersion7(), zero, Day(0))), 422).ShouldBe("account.archived");
    }

    [Fact]
    public async Task Reverse_BeforeTheFirstRun_Is404SettingsNotFound() =>
        Code(await ReverseAsync(Reversal(Guid.CreateVersion7(), Guid.CreateVersion7(), Day(0))), 404).ShouldBe("settings.not_found");

    [Fact]
    public async Task ABalance_IsUnknownToBudgetsReversalRoute()
    {
        await SaveSettingsAsync();
        var bank = await CreateAccountAsync("Main bank", "PLN", "Bank");
        var observed = Guid.CreateVersion7();
        await BalancesAsync(Balances(Day(-1), (observed, bank, "40", "PLN")));

        Code(await JournalReverseAsync(Reversal(Guid.CreateVersion7(), observed, Day(0))), 404).ShouldBe("entry.not_found");
        History(await HistoryAsync(bank.ToString())).ShouldHaveSingleItem().ReversedBy.ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"id":"ID","reversedEntryId":"ENTRY","occurredOn":"DAY","note":" Typo"}""", "note", "NoSurroundingWhiteSpace")]
    [InlineData("""{"id":"ID","reversedEntryId":"ENTRY","occurredOn":"DAY","tags":["a","a"]}""", "tags", "DistinctTags")]
    [InlineData("""{"id":"ID","reversedEntryId":"ENTRY","occurredOn":"15.01.2026"}""", "occurredOn", RequestBody.UnreadableRule)]
    [InlineData("""{"id":"ID","reversedEntryId":"ENTRY","occurredOn":"DAY","reason":"typo"}""", "reason", RequestBody.UnreadableRule)]
    public async Task Reverse_WithInvalidInput_Is400ValidationFailed_AtTheField(string template, string field, string rule)
    {
        var json = template
            .Replace("ID", Guid.CreateVersion7().ToString(), StringComparison.Ordinal)
            .Replace("ENTRY", Guid.CreateVersion7().ToString(), StringComparison.Ordinal)
            .Replace("DAY", Day(0), StringComparison.Ordinal);

        var parameters = Parameters(await ReverseAsync(json), 400);

        parameters["field"].ShouldBe(field);
        parameters["rule"].ShouldBe(rule);
    }

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(offset)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Body(Guid id, string name, string currency, string kind) =>
        $$"""{"id":"{{id}}","name":"{{name}}","currency":"{{currency}}","kind":"{{kind}}"}""";

    private static string Balances(string day, params (Guid Id, Guid Account, string Amount, string Currency)[] lines)
    {
        var body = string.Join(",", lines.Select(line =>
            $$$"""{"id":"{{{line.Id}}}","accountId":"{{{line.Account}}}","balance":{"amount":"{{{line.Amount}}}","currency":"{{{line.Currency}}}"}}"""));
        var group = lines.Length > 1 ? $"\"groupId\":\"{Guid.CreateVersion7()}\"," : string.Empty;
        return "{" + group + "\"occurredOn\":\"" + day + "\",\"lines\":[" + body + "]}";
    }

    private static string Reversal(Guid id, Guid reversedEntryId, string day, string more = "") =>
        "{\"id\":\"" + id + "\",\"reversedEntryId\":\"" + reversedEntryId + "\",\"occurredOn\":\"" + day + "\"" + more + "}";

    // The recorded balance as JSON, without the instant it was recorded (set by the clock).
    private static string Json(BalanceObservationDto observation)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(observation, FinTrackJson.Options))!.AsObject();
        node.Remove("recordedAt");
        return node.ToJsonString();
    }

    private async Task<Guid> CreateAccountAsync(string name, string currency, string kind)
    {
        var id = Guid.CreateVersion7();
        (await CreateAsync(Body(id, name, currency, kind))).ShouldBeOfType<NoContentResult>();
        return id;
    }

    private async Task SaveSettingsAsync()
    {
        await using var scope = await ScopeAsync();
        var request = JsonRequest("""{"reportingCurrency":"PLN","timeZone":"Etc/UTC","locale":"pl-PL"}""");
        (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsFunction>(scope.ServiceProvider).Run(request, Cancellation)).ShouldBeOfType<NoContentResult>();
    }

    private async Task<IActionResult> CreateAsync(string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<CreateAccountFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<IActionResult> RenameAsync(string id, string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<RenameAccountFunction>(scope.ServiceProvider).Run(JsonRequest(json), id, Cancellation);
    }

    private async Task<IActionResult> PurposeAsync(string id, string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<SetAccountPurposeFunction>(scope.ServiceProvider).Run(JsonRequest(json), id, Cancellation);
    }

    private async Task<IActionResult> ArchiveAsync(string id)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<ArchiveAccountFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, id, Cancellation);
    }

    private async Task<IActionResult> UnarchiveAsync(string id)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<UnarchiveAccountFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, id, Cancellation);
    }

    private async Task<IActionResult> BalancesAsync(string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<RecordAccountBalancesFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<IActionResult> ListAsync(string query = "")
    {
        await using var scope = await ScopeAsync();
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query.Length == 0 ? null : query);
        return await ActivatorUtilities.CreateInstance<GetAccountsFunction>(scope.ServiceProvider).Run(request, Cancellation);
    }

    private async Task<IActionResult> HistoryAsync(string id)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<GetAccountBalanceHistoryFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, id, Cancellation);
    }

    private async Task<IActionResult> ReverseAsync(string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<ReverseBalanceObservationFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<IActionResult> JournalReverseAsync(string json)
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<ReverseEntryFunction>(scope.ServiceProvider).Run(JsonRequest(json), Cancellation);
    }

    private async Task<IActionResult> JournalAsync()
    {
        await using var scope = await ScopeAsync();
        return await ActivatorUtilities.CreateInstance<GetJournalFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, Cancellation);
    }

    // What the worker middleware does per request: indexes once, then the owner.
    private async Task<AsyncServiceScope> ScopeAsync()
    {
        await fixture.Services.GetRequiredService<MongoIndexRunner>().EnsureCreatedAsync(Cancellation);
        var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedOwnerContext>().Set(owner);
        return scope;
    }

    private static HttpRequest JsonRequest(string json)
    {
        var request = new DefaultHttpContext().Request;
        request.ContentType = "application/json";
        request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return request;
    }

    private static IReadOnlyList<AccountDto> Accounts(IActionResult result) =>
        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<AccountDto>>()!;

    private static IReadOnlyList<BalanceObservationDto> History(IActionResult result) =>
        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<BalanceObservationDto>>()!;

    private static string Code(IActionResult result, int status) =>
        (string)Problem(result, status).Extensions["code"]!;

    private static IReadOnlyDictionary<string, object> Parameters(IActionResult result, int status)
    {
        var problem = Problem(result, status);
        problem.Extensions["code"].ShouldBe(ErrorCodes.ValidationFailed);
        return problem.Extensions["params"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()!;
    }

    private static ProblemDetails Problem(IActionResult result, int status)
    {
        var objectResult = result.ShouldBeOfType<ObjectResult>();
        objectResult.StatusCode.ShouldBe(status);
        return objectResult.Value.ShouldBeOfType<ProblemDetails>();
    }
}
