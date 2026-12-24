using Contract = FinTrack.Budget.Contracts.V1.Allocations;
using Model = FinTrack.Budget.Domain.Allocations;

namespace FinTrack.Budget.Application.Tests.Allocations;

/// <summary>
/// The V1 contract has its own copies of the allocation cap and stage (Contracts may not reference Domain). Their member names are the JSON names,
/// so the copies must stay identical; the mapping of each member to its namesake is covered by the preview's handler tests.
/// </summary>
public class AllocationContractEnumTests
{
    [Fact]
    public void AllocationCaps_Match() =>
        Enum.GetNames<Contract.AllocationCap>().ShouldBe(Enum.GetNames<Model.AllocationCap>());

    [Fact]
    public void AllocationStages_Match() =>
        Enum.GetNames<Contract.AllocationStage>().ShouldBe(Enum.GetNames<Model.AllocationStage>());
}
