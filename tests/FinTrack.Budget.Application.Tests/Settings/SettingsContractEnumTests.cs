using Contract = FinTrack.Budget.Contracts.V1.Settings;
using Model = FinTrack.Budget.Domain.Settings;

namespace FinTrack.Budget.Application.Tests.Settings;

/// <summary>
/// The V1 contract has its own copy of <c>RemainderPolicy</c> (Contracts may not reference Domain). The member names are the JSON and the
/// stored names, so the two copies must stay identical.
/// </summary>
public class SettingsContractEnumTests
{
    [Fact]
    public void RemainderPolicies_Match()
    {
        Enum.GetNames<Contract.RemainderPolicy>().ShouldBe(["Ask", "ExtraDeposit", "RepayLoan", "Prepay"]);
        Enum.GetNames<Model.RemainderPolicy>().ShouldBe(Enum.GetNames<Contract.RemainderPolicy>());
    }
}
