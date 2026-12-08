using FinTrack.Budget.Application.Allocations;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Plans;
using FinTrack.Shared.Kernel.Time;
using FluentValidation.Results;
using ContractPauseMode = FinTrack.Budget.Contracts.V1.Plans.PauseMode;
using ContractRequests = FinTrack.Budget.Contracts.V1.Plans;

namespace FinTrack.Budget.Application.Tests.Plans;

/// <summary>
/// The shape checks of <c>PausePlans</c> and <c>ChangePlanPauses</c> (plan 2 step 10, C12) with the rule and the path of each failure: 1 to
/// 50 lines, every ID different (the group's included), a plan once in a pause request and a pause once in a change request, IDs not
/// empty, a defined mode, note and tags.
/// </summary>
public class BulkPauseValidatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly YearMonth M = new(2026, 12);

    // ---- PausePlans -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void APauseRequest_WithOneToFiftyLinesAndAGroup_IsValid()
    {
        Failures(Pauses(Guid.CreateVersion7(), PauseLine())).ShouldBeEmpty();
        Failures(Pauses(Guid.CreateVersion7(), [.. Enumerable.Range(0, ContractRequests.PausePlansRequest.MaxLines).Select(_ => PauseLine())])).ShouldBeEmpty();
    }

    [Fact]
    public void APauseRequest_NeedsAGroup_AndBetweenOneAndFiftyLines()
    {
        Failures(Pauses(Guid.Empty, PauseLine())).ShouldBe([("GroupId", "NotEmptyValidator")]);
        Failures(Pauses(Guid.CreateVersion7())).ShouldBe([("Lines", "NotEmptyValidator")]);
        Failures(Pauses(Guid.CreateVersion7(), [.. Enumerable.Range(0, ContractRequests.PausePlansRequest.MaxLines + 1).Select(_ => PauseLine())]))
            .ShouldBe([("Lines", PreviewAllocationValidator.TooManyLines)]);
    }

    [Fact]
    public void APauseRequest_HasDifferentIds_AndEachPlanOnce()
    {
        var pause = Guid.CreateVersion7();
        var group = Guid.CreateVersion7();
        var plan = Guid.CreateVersion7();

        Failures(Pauses(group, PauseLine(pause: pause), PauseLine(pause: pause))).ShouldBe([("Lines", RaiseLimit.DistinctIds)]);
        Failures(Pauses(group, PauseLine(pause: group))).ShouldBe([("Lines", RaiseLimit.DistinctIds)]);
        Failures(Pauses(group, PauseLine(plan: plan), PauseLine(plan: plan))).ShouldBe([("Lines", PausePlansValidator.DistinctPlans)]);
    }

    [Fact]
    public void APauseLine_NeedsItsIds_AndEveryLineIsChecked()
    {
        var group = Guid.CreateVersion7();

        Failures(Pauses(group, PauseLine(plan: Guid.Empty))).ShouldBe([("Lines[0].PlanId", "NotEmptyValidator")]);
        Failures(Pauses(group, PauseLine(), PauseLine(pause: Guid.Empty))).ShouldBe([("Lines[1].PauseId", "NotEmptyValidator")]);
        Failures(Pauses(group, PauseLine(), null!)).ShouldBe([("Lines[1]", "NotNullValidator")]);
    }

    [Fact]
    public void APauseRequest_NeedsADefinedMode_AndHasTheNoteAndTagRules()
    {
        Failures(Pauses(Guid.CreateVersion7(), PauseLine()) with { Mode = (ContractPauseMode)7 }).ShouldBe([("Mode", "EnumValidator")]);
        Failures(Pauses(Guid.CreateVersion7(), PauseLine()) with { Note = " Quiet" }).ShouldContain(("Note", "NoSurroundingWhiteSpace"));
        Failures(Pauses(Guid.CreateVersion7(), PauseLine()) with { Tags = ["a", "A"] }).ShouldContain(("Tags", EntryRules.DistinctTags));
        Failures(Pauses(Guid.CreateVersion7(), PauseLine()) with { Tags = [" a"] }).ShouldContain(("Tags[0]", "NoSurroundingWhiteSpace"));
    }

    // ---- ChangePlanPauses -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void AChangeRequest_WithOneToFiftyLinesAndAGroup_IsValid_AndTwoPausesOfOnePlanAreAllowed()
    {
        var plan = Guid.CreateVersion7();

        Failures(Changes(Guid.CreateVersion7(), ChangeLine())).ShouldBeEmpty();
        Failures(Changes(Guid.CreateVersion7(), [.. Enumerable.Range(0, ContractRequests.ChangePlanPausesRequest.MaxLines).Select(_ => ChangeLine())])).ShouldBeEmpty();
        Failures(Changes(Guid.CreateVersion7(), ChangeLine(plan: plan), ChangeLine(plan: plan))).ShouldBeEmpty();
    }

    [Fact]
    public void AChangeRequest_NeedsAGroup_AndBetweenOneAndFiftyLines()
    {
        Failures(Changes(Guid.Empty, ChangeLine())).ShouldBe([("GroupId", "NotEmptyValidator")]);
        Failures(Changes(Guid.CreateVersion7())).ShouldBe([("Lines", "NotEmptyValidator")]);
        Failures(Changes(Guid.CreateVersion7(), [.. Enumerable.Range(0, ContractRequests.ChangePlanPausesRequest.MaxLines + 1).Select(_ => ChangeLine())]))
            .ShouldBe([("Lines", PreviewAllocationValidator.TooManyLines)]);
    }

    [Fact]
    public void AChangeRequest_HasDifferentIds_AndEachPauseOnce()
    {
        var id = Guid.CreateVersion7();
        var group = Guid.CreateVersion7();
        var pause = Guid.CreateVersion7();

        Failures(Changes(group, ChangeLine(id: id), ChangeLine(id: id))).ShouldBe([("Lines", RaiseLimit.DistinctIds)]);
        Failures(Changes(group, ChangeLine(id: group))).ShouldBe([("Lines", RaiseLimit.DistinctIds)]);
        Failures(Changes(group, ChangeLine(pause: pause), ChangeLine(pause: pause))).ShouldBe([("Lines", ChangePlanPausesValidator.DistinctPauses)]);
    }

    [Fact]
    public void AChangeLine_NeedsItsIds_AndADefinedMode_AndEveryLineIsChecked()
    {
        var group = Guid.CreateVersion7();

        Failures(Changes(group, ChangeLine(id: Guid.Empty))).ShouldBe([("Lines[0].Id", "NotEmptyValidator")]);
        Failures(Changes(group, ChangeLine(), ChangeLine(plan: Guid.Empty))).ShouldBe([("Lines[1].PlanId", "NotEmptyValidator")]);
        Failures(Changes(group, ChangeLine(pause: Guid.Empty))).ShouldBe([("Lines[0].PauseId", "NotEmptyValidator")]);
        Failures(Changes(group, ChangeLine(), ChangeLine() with { Mode = (ContractPauseMode)7 })).ShouldBe([("Lines[1].Mode", "EnumValidator")]);
        Failures(Changes(group, ChangeLine(), null!)).ShouldBe([("Lines[1]", "NotNullValidator")]);
    }

    [Fact]
    public void AChangeRequest_HasTheNoteAndTagRules()
    {
        Failures(Changes(Guid.CreateVersion7(), ChangeLine()) with { Note = " Resume" }).ShouldContain(("Note", "NoSurroundingWhiteSpace"));
        Failures(Changes(Guid.CreateVersion7(), ChangeLine()) with { Tags = ["a", "A"] }).ShouldContain(("Tags", EntryRules.DistinctTags));
        Failures(Changes(Guid.CreateVersion7(), ChangeLine()) with { Tags = [" a"] }).ShouldContain(("Tags[0]", "NoSurroundingWhiteSpace"));
    }

    private static PausePlans Pauses(Guid group, params PausePlansLine[] lines) =>
        new(group, M, null, ContractPauseMode.Skip, Today, lines, null, []);

    private static PausePlansLine PauseLine(Guid? plan = null, Guid? pause = null) => new(plan ?? Guid.CreateVersion7(), pause ?? Guid.CreateVersion7());

    private static ChangePlanPauses Changes(Guid group, params ChangePlanPausesLine[] lines) => new(group, Today, lines, null, []);

    private static ChangePlanPausesLine ChangeLine(Guid? id = null, Guid? plan = null, Guid? pause = null) =>
        new(id ?? Guid.CreateVersion7(), plan ?? Guid.CreateVersion7(), pause ?? Guid.CreateVersion7(), M, ContractPauseMode.Skip, null);

    private static List<(string, string)> Failures(PausePlans command) => Pairs(new PausePlansValidator().Validate(command));

    private static List<(string, string)> Failures(ChangePlanPauses command) => Pairs(new ChangePlanPausesValidator().Validate(command));

    private static List<(string, string)> Pairs(ValidationResult result) => [.. result.Errors.Select(error => (error.PropertyName, error.ErrorCode))];
}
