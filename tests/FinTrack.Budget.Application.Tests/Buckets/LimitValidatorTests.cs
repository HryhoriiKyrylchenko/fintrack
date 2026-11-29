using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FluentValidation.Results;

namespace FinTrack.Budget.Application.Tests.Buckets;

/// <summary>
/// The shape checks of <c>SetBucketLimit</c> and of a deposit's limit raise (plan 1b B12, B15): a group ID exactly when there is a
/// raise, an ID and a limit above zero in the deposit's currency, and every ID of the command different.
/// </summary>
public class LimitValidatorTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly Guid Bucket = Guid.CreateVersion7();

    [Fact]
    public void ALimit_OrItsRemoval_IsValid_AndNeedsABucket()
    {
        Failures(new SetBucketLimit(Guid.CreateVersion7(), Bucket, Pln(10m), Today, "Goal", ["house"])).ShouldBeEmpty();
        Failures(new SetBucketLimit(Guid.CreateVersion7(), Bucket, null, Today, null, [])).ShouldBeEmpty();
        Failures(new SetBucketLimit(Guid.CreateVersion7(), Guid.Empty, null, Today, null, [])).ShouldBe([("BucketId", "NotEmptyValidator")]);
    }

    [Fact]
    public void ALimit_HasTheNoteAndTagRules()
    {
        Failures(new SetBucketLimit(Guid.CreateVersion7(), Bucket, null, Today, " Goal", [])).ShouldContain(("Note", "NoSurroundingWhiteSpace"));
        Failures(new SetBucketLimit(Guid.CreateVersion7(), Bucket, null, Today, null, ["a", "A"])).ShouldContain(("Tags", EntryRules.DistinctTags));
        Failures(new SetBucketLimit(Guid.CreateVersion7(), Bucket, null, Today, null, [" a"])).ShouldContain(("Tags[0]", "NoSurroundingWhiteSpace"));
    }

    [Fact]
    public void ADepositWithARaiseAndAGroup_IsValid_AndOneWithoutEither_Too()
    {
        Failures(Deposit(new RaiseLimit(Guid.CreateVersion7(), Pln(200m)), Guid.CreateVersion7())).ShouldBeEmpty();
        Failures(Deposit(null, null)).ShouldBeEmpty();
    }

    [Fact]
    public void AGroup_IsRequiredWithARaise_AndRefusedWithoutOne()
    {
        Failures(Deposit(new RaiseLimit(Guid.CreateVersion7(), Pln(200m)), null)).ShouldBe([("GroupId", "NotNullValidator")]);
        Failures(Deposit(null, Guid.CreateVersion7())).ShouldBe([("GroupId", "NullValidator")]);
    }

    [Fact]
    public void ARaise_NeedsAnIdAndALimit_WhoseValueTheWritePathChecks()
    {
        var group = Guid.CreateVersion7();

        Failures(Deposit(new RaiseLimit(Guid.Empty, Pln(200m)), group)).ShouldContain(("RaiseLimit.Id", "NotEmptyValidator"));
        Failures(Deposit(new RaiseLimit(Guid.CreateVersion7(), null!), group)).ShouldBe([("RaiseLimit.Limit", "NotNullValidator")]);
        Failures(Deposit(new RaiseLimit(Guid.CreateVersion7(), Pln(0m)), group)).ShouldBeEmpty();
        Failures(Deposit(new RaiseLimit(Guid.CreateVersion7(), Money.From(200m, Currency.Eur)), group)).ShouldBeEmpty();
    }

    [Fact]
    public void TheDepositsIdTheRaisesIdAndTheGroup_AreAllDifferent()
    {
        var id = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();

        Failures(Deposit(new RaiseLimit(id, Pln(200m)), other, id)).ShouldBe([("RaiseLimit.Id", RaiseLimit.DistinctIds)]);
        Failures(Deposit(new RaiseLimit(other, Pln(200m)), other, id)).ShouldBe([("RaiseLimit.Id", RaiseLimit.DistinctIds)]);
        Failures(Deposit(new RaiseLimit(other, Pln(200m)), id, id)).ShouldBe([("GroupId", RaiseLimit.DistinctIds)]);
    }

    private static AddDeposit Deposit(RaiseLimit? raise, Guid? group, Guid? id = null) =>
        new(id ?? Guid.CreateVersion7(), Pln(150m), Today, Bucket, null, null, [], null, raise, group);

    private static List<(string, string)> Failures(SetBucketLimit command) => Pairs(new SetBucketLimitValidator().Validate(command));

    private static List<(string, string)> Failures(AddDeposit command) => Pairs(new AddDepositValidator().Validate(command));

    private static List<(string, string)> Pairs(ValidationResult result) => [.. result.Errors.Select(error => (error.PropertyName, error.ErrorCode))];

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
