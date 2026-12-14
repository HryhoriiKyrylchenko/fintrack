using FinTrack.Tests.Common;

namespace FinTrack.Accounts.Domain.Tests.Architecture;

/// <summary>
/// The Accounts domain has no references to infrastructure, MongoDB, Functions or the mediator library, does not know its own outer
/// layers, and knows nothing of Budget (CLAUDE.md rules 3 and 4).
/// </summary>
public class DomainDependencyTests
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "MongoDB.",
        "Mediator",
        "Microsoft.Azure.Functions",
        "Microsoft.AspNetCore",
        "MudBlazor",
        "FinTrack.Shared.Infrastructure",
        "FinTrack.Accounts.Application",
        "FinTrack.Accounts.Infrastructure",
        "FinTrack.Accounts.Contracts",
        "FinTrack.Budget.",
    ];

    [Fact]
    public void DomainAssembly_DoesNotReferenceInfrastructureFrameworksOrBudget() =>
        AssemblyGraph.ForbiddenReferences(typeof(AssemblyMarker).Assembly, ForbiddenPrefixes).ShouldBeEmpty();
}
