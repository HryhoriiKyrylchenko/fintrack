using AccountsContract = FinTrack.Accounts.Contracts.V1;
using Contract = FinTrack.Budget.Contracts.V1.Reconciliation;

namespace FinTrack.Budget.Application.Tests.Reconciliation;

/// <summary>
/// Reconciliation's contract has its own copy of the Accounts context's purpose (Budget's Contracts reference nothing but the kernel,
/// ARCHITECTURE 2.6). The member names are the JSON names, so the two must stay identical.
/// </summary>
public class ReconciliationContractEnumTests
{
    [Fact]
    public void Purposes_Match() =>
        Enum.GetNames<Contract.ReconciliationAccountPurpose>().ShouldBe(Enum.GetNames<AccountsContract.AccountPurpose>());
}
