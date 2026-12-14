using System.Xml.Linq;
using FinTrack.Tests.Common;

namespace FinTrack.Accounts.Application.Tests.Architecture;

/// <summary>
/// The Accounts application layer may use the mediator library and FluentValidation, but not MongoDB, Functions or any infrastructure
/// project (CLAUDE.md rule 4); of Budget it knows only <c>FinTrack.Budget.Contracts</c>, for the owner's settings (rule 3, plan 2 step 16).
/// </summary>
public class ApplicationDependencyTests
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "MongoDB.",
        "Microsoft.Azure.Functions",
        "Microsoft.AspNetCore",
        "MudBlazor",
        "FinTrack.Shared.Infrastructure",
        "FinTrack.Accounts.Infrastructure",
    ];

    [Fact]
    public void ApplicationAssembly_DoesNotReferenceInfrastructureOrFrameworks() =>
        AssemblyGraph.ForbiddenReferences(typeof(AssemblyMarker).Assembly, ForbiddenPrefixes).ShouldBeEmpty();

    [Fact]
    public void ApplicationAssembly_UsesBudgetContracts_AndNothingElseOfBudget() =>
        AssemblyGraph.ReferencedAssemblyNames(typeof(AssemblyMarker).Assembly)
            .Where(name => name.StartsWith("FinTrack.Budget.", StringComparison.Ordinal))
            .ShouldBe(["FinTrack.Budget.Contracts"]);

    [Fact]
    public void ApplicationProject_DeclaresBudgetContracts_AndNothingElseOfBudget()
    {
        var project = Path.Combine(RepositoryRoot(), "src", "Accounts", "FinTrack.Accounts.Application", "FinTrack.Accounts.Application.csproj");

        var references = XDocument.Load(project).Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value.Replace('\\', '/')))
            .Where(name => name.StartsWith("FinTrack.Budget.", StringComparison.Ordinal));

        references.ShouldBe(["FinTrack.Budget.Contracts"]);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FinTrack.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root (FinTrack.sln) was not found.");
    }
}
