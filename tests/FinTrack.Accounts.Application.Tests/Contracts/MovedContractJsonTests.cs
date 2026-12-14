// Compares the moved DTOs with Budget's V1 accounts DTOs; step 17 deletes this test with the Budget copies.
using System.Text.Json;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Monetary;
using BudgetV1 = FinTrack.Budget.Contracts.V1.Accounts;
using BudgetJournalV1 = FinTrack.Budget.Contracts.V1.Journal;
using Moved = FinTrack.Accounts.Contracts.V1;

namespace FinTrack.Accounts.Application.Tests.Contracts;

/// <summary>
/// The account contracts move from <c>BudgetV1.Contracts</c> V1 to <c>Accounts.Contracts</c> V1 unchanged (plan 2 C22, step 16): with the
/// same values, each moved type writes the same JSON as Budget's, and reads Budget's JSON back to the same value, so the Web app and any
/// client see no difference when step 17 switches the routes. The reversal of a balance has Budget's <c>ReverseEntryRequest</c> shape.
/// </summary>
public class MovedContractJsonTests
{
    private static readonly Guid Id = Guid.Parse("01940000-0000-7000-8000-000000000001");
    private static readonly Guid Other = Guid.Parse("01940000-0000-7000-8000-000000000002");
    private static readonly Guid Group = Guid.Parse("01940000-0000-7000-8000-000000000003");
    private static readonly DateOnly Day = new(2026, 1, 14);

    public static TheoryData<string> Kinds => [.. Enum.GetNames<BudgetV1.AccountKind>()];

    [Fact]
    public void AnAccount_WithABalance_IsWrittenAsInBudget() =>
        Same(
            new Moved.AccountDto(Id, "Main bank", Currency.Pln, Moved.AccountKind.Bank, Moved.AccountStatus.Active, Money.From(1250.4m, Currency.Pln), Day),
            new BudgetV1.AccountDto(Id, "Main bank", Currency.Pln, BudgetV1.AccountKind.Bank, BudgetV1.AccountStatus.Active, Money.From(1250.4m, Currency.Pln), Day));

    [Fact]
    public void AnArchivedAccount_WithoutABalance_IsWrittenAsInBudget() =>
        Same(
            new Moved.AccountDto(Id, "Wallet", Currency.Eur, Moved.AccountKind.Cash, Moved.AccountStatus.Archived, null, null),
            new BudgetV1.AccountDto(Id, "Wallet", Currency.Eur, BudgetV1.AccountKind.Cash, BudgetV1.AccountStatus.Archived, null, null));

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryKind_IsWrittenAsInBudget(string kind) =>
        Same(
            new Moved.CreateAccountRequest(Id, "Savings", Currency.Usd, Enum.Parse<Moved.AccountKind>(kind)),
            new BudgetV1.CreateAccountRequest(Id, "Savings", Currency.Usd, Enum.Parse<BudgetV1.AccountKind>(kind)));

    [Fact]
    public void TheQueryAndTheRename_AreWrittenAsInBudget()
    {
        Same(new Moved.GetAccounts(), new BudgetV1.GetAccounts());
        Same(new Moved.GetAccounts(IncludeArchived: true), new BudgetV1.GetAccounts(IncludeArchived: true));
        Same(new Moved.RenameAccountRequest("Purse"), new BudgetV1.RenameAccountRequest("Purse"));
    }

    [Fact]
    public void RecordedBalances_WithAndWithoutTheOptionalFields_AreWrittenAsInBudget()
    {
        Same(
            new Moved.RecordAccountBalancesRequest(Day, [new(Id, Other, Money.From(0m, Currency.Pln)), new(Other, Id, Money.From(40m, Currency.Eur))], Group, "Statement", ["bank"]),
            new BudgetV1.RecordAccountBalancesRequest(Day, [new(Id, Other, Money.From(0m, Currency.Pln)), new(Other, Id, Money.From(40m, Currency.Eur))], Group, "Statement", ["bank"]));
        Same(
            new Moved.RecordAccountBalancesRequest(Day, [new(Id, Other, Money.From(5m, Currency.Pln))]),
            new BudgetV1.RecordAccountBalancesRequest(Day, [new(Id, Other, Money.From(5m, Currency.Pln))]));
    }

    [Fact]
    public void TheReversalOfABalance_HasTheShapeOfBudgetsReverseEntryRequest()
    {
        Same(
            new Moved.ReverseBalanceObservationRequest(Id, Other, Day, "Typo", ["fix"]),
            new BudgetJournalV1.ReverseEntryRequest(Id, Other, Day, "Typo", ["fix"]));
        Same(new Moved.ReverseBalanceObservationRequest(Id, Other, Day), new BudgetJournalV1.ReverseEntryRequest(Id, Other, Day));
    }

    [Fact]
    public void TheMovedTypes_HaveTheSamePropertiesInTheSameOrder()
    {
        Properties<Moved.AccountDto>().ShouldBe(Properties<BudgetV1.AccountDto>());
        Properties<Moved.CreateAccountRequest>().ShouldBe(Properties<BudgetV1.CreateAccountRequest>());
        Properties<Moved.RenameAccountRequest>().ShouldBe(Properties<BudgetV1.RenameAccountRequest>());
        Properties<Moved.RecordAccountBalancesRequest>().ShouldBe(Properties<BudgetV1.RecordAccountBalancesRequest>());
        Properties<Moved.AccountBalanceLineRequest>().ShouldBe(Properties<BudgetV1.AccountBalanceLineRequest>());
        Properties<Moved.GetAccounts>().ShouldBe(Properties<BudgetV1.GetAccounts>());
        Properties<Moved.ReverseBalanceObservationRequest>().ShouldBe(Properties<BudgetJournalV1.ReverseEntryRequest>());
        Enum.GetNames<Moved.AccountKind>().ShouldBe(Enum.GetNames<BudgetV1.AccountKind>());
        Enum.GetNames<Moved.AccountStatus>().ShouldBe(Enum.GetNames<BudgetV1.AccountStatus>());
    }

    // The same JSON both ways, and Budget's JSON read as the moved type gives the same value back.
    private static void Same<TMoved, TBudget>(TMoved moved, TBudget budget)
    {
        var json = JsonSerializer.Serialize(budget, FinTrackJson.Options);
        JsonSerializer.Serialize(moved, FinTrackJson.Options).ShouldBe(json);
        JsonSerializer.Serialize(JsonSerializer.Deserialize<TMoved>(json, FinTrackJson.Options), FinTrackJson.Options).ShouldBe(json);
    }

    private static List<(string, string)> Properties<T>() =>
        [.. typeof(T).GetProperties().Select(property => (property.Name, Describe(property.PropertyType)))];

    // The contracts' own types (enums, lines) are compared by name only, since each contract has its own copy.
    private static string Describe(Type type) =>
        Nullable.GetUnderlyingType(type) is { } inner ? Describe(inner) + "?"
        : type.IsEnum || (type.Namespace?.StartsWith("FinTrack.", StringComparison.Ordinal) == true && type.Namespace.Contains(".Contracts.", StringComparison.Ordinal)) ? type.Name
        : type.IsGenericType ? $"{type.Name}<{string.Join(",", type.GetGenericArguments().Select(Describe))}>"
        : type.FullName!;
}
