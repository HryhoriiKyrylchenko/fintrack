using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain.State;
using Model = FinTrack.Accounts.Domain.Accounts;

namespace FinTrack.Accounts.Application.Accounts;

/// <summary>
/// Converts between the V1 contract's account types and the domain's. Written out member by member: the two sets of enums are separate
/// on purpose (Contracts may not reference Domain), and a new member must be mapped deliberately (an unmapped one throws, a bug).
/// </summary>
internal static class AccountContractMapping
{
    public static Model.AccountKind ToDomain(AccountKind kind) => kind switch
    {
        AccountKind.Bank => Model.AccountKind.Bank,
        AccountKind.Cash => Model.AccountKind.Cash,
        AccountKind.Other => Model.AccountKind.Other,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown account kind."),
    };

    public static AccountKind ToContract(Model.AccountKind kind) => kind switch
    {
        Model.AccountKind.Bank => AccountKind.Bank,
        Model.AccountKind.Cash => AccountKind.Cash,
        Model.AccountKind.Other => AccountKind.Other,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown account kind."),
    };

    public static Model.AccountPurpose ToDomain(AccountPurpose purpose) => purpose switch
    {
        AccountPurpose.Savings => Model.AccountPurpose.Savings,
        AccountPurpose.Spending => Model.AccountPurpose.Spending,
        _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown account purpose."),
    };

    public static AccountPurpose ToContract(Model.AccountPurpose purpose) => purpose switch
    {
        Model.AccountPurpose.Savings => AccountPurpose.Savings,
        Model.AccountPurpose.Spending => AccountPurpose.Spending,
        _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown account purpose."),
    };

    public static AccountStatus ToContract(Model.AccountStatus status) => status switch
    {
        Model.AccountStatus.Active => AccountStatus.Active,
        Model.AccountStatus.Archived => AccountStatus.Archived,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown account status."),
    };

    /// <summary>The account with its latest balance as of the day asked, or none.</summary>
    public static AccountDto ToDto(Model.Account account, ObservedBalance? latest) => new(
        account.Id,
        account.Name,
        account.Currency,
        ToContract(account.Kind),
        ToContract(account.Status),
        latest?.Balance,
        latest?.ObservedOn,
        ToContract(account.Purpose));

    /// <summary>The account with its balance on a day, or none.</summary>
    public static AccountBalanceOnDto ToBalanceOnDto(Model.Account account, ObservedBalance? balance) => new(
        account.Id,
        account.Name,
        account.Currency,
        ToContract(account.Kind),
        ToContract(account.Status),
        balance?.Balance,
        balance?.ObservedOn,
        ToContract(account.Purpose));
}
