using Contract = FinTrack.Budget.Contracts.V1.Accounts;
using Model = FinTrack.Budget.Domain.Accounts;

namespace FinTrack.Budget.Application.Tests.Accounts;

/// <summary>
/// The V1 contract has its own copies of the account enums (Contracts may not reference Domain). Their member names are the JSON and the
/// stored names, so the two copies must stay identical.
/// </summary>
public class AccountContractEnumTests
{
    [Fact]
    public void Kinds_Match() => Enum.GetNames<Contract.AccountKind>().ShouldBe(Enum.GetNames<Model.AccountKind>());

    [Fact]
    public void Statuses_Match() => Enum.GetNames<Contract.AccountStatus>().ShouldBe(Enum.GetNames<Model.AccountStatus>());
}
