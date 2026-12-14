using FinTrack.Accounts.Application.Journal;
using FluentValidation.Results;

namespace FinTrack.Accounts.Application.Tests.Journal;

/// <summary>
/// The shape checks of <see cref="ReverseBalanceObservation"/> (plan 2 step 16): the note and tag rules of every journal command, copied
/// from Budget's <c>EntryRules</c>; the IDs are checked by the writer (<c>id.invalid</c>), as in Budget's <c>ReverseEntry</c>.
/// </summary>
public class ReverseBalanceObservationValidatorTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);

    [Fact]
    public void AnOrdinaryReversal_IsValid() =>
        Failures(Command()).ShouldBeEmpty();

    [Fact]
    public void ANote_IsOptional_ButNotEmpty_NorWithSurroundingSpace_NorWithATab_NorTooLong()
    {
        Failures(Command(note: "Typo\nin the statement")).ShouldBeEmpty();
        Failures(Command(note: "")).ShouldBe([("Note", "NotEmptyValidator")]);
        Failures(Command(note: " Typo")).ShouldBe([("Note", "NoSurroundingWhiteSpace")]);
        Failures(Command(note: "Ty\tpo")).ShouldBe([("Note", "NoControlCharacters")]);
        Failures(Command(note: new string('a', 500))).ShouldBeEmpty();
        Failures(Command(note: new string('a', 501))).ShouldBe([("Note", "MaximumLengthValidator")]);
    }

    [Fact]
    public void Tags_AreDistinct_TenAtMost_AndEachHasTheTagRules()
    {
        Failures(Command(tags: ["fix", "FIX"])).ShouldBe([("Tags", EntryRules.DistinctTags)]);
        Failures(Command(tags: [.. Enumerable.Range(1, 10).Select(number => $"t{number}")])).ShouldBeEmpty();
        Failures(Command(tags: [.. Enumerable.Range(1, 11).Select(number => $"t{number}")])).ShouldBe([("Tags", EntryRules.TooManyTags)]);
        Failures(Command(tags: [" fix"])).ShouldBe([("Tags[0]", "NoSurroundingWhiteSpace")]);
        Failures(Command(tags: [""])).ShouldBe([("Tags[0]", "NotEmptyValidator")]);
        Failures(Command() with { Tags = null! }).ShouldBe([("Tags", "NotNullValidator")]);
    }

    private static ReverseBalanceObservation Command(string? note = null, IReadOnlyList<string>? tags = null) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), Today, note, tags ?? []);

    private static List<(string, string)> Failures(ReverseBalanceObservation command) => Pairs(new ReverseBalanceObservationValidator().Validate(command));

    private static List<(string, string)> Pairs(ValidationResult result) => [.. result.Errors.Select(error => (error.PropertyName, error.ErrorCode))];
}
