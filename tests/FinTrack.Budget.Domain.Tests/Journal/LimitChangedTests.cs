using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;

namespace FinTrack.Budget.Domain.Tests.Journal;

/// <summary><c>LimitChanged</c> (ARCHITECTURE 4.2, 4.6, plan 1b B12): the values, every rule, and the content a repeat compares.</summary>
public class LimitChangedTests
{
    private static readonly OwnerId Owner = OwnerId.From(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));
    private static readonly BucketId Cushion = BucketId.From(Guid.Parse("01900000-0000-7000-8000-000000000001"));
    private static readonly BucketId Holiday = BucketId.From(Guid.Parse("01900000-0000-7000-8000-000000000002"));
    private static readonly JournalEntryId EntryId = JournalEntryId.From(Guid.Parse("01900000-0000-7000-8000-0000000000aa"));
    private static readonly DateOnly Today = new(2026, 1, 15);
    private static readonly EntryInfo Info = new("Goal", ["house"], EntrySource.Manual);

    [Fact]
    public void ALimit_HoldsTheValues_AndIsADefinitionEntry()
    {
        var changed = LimitChanged.Create(EntryId, Owner, Cushion, Pln(5000m), Today.AddDays(-3), Today, Info, FakeClock.DefaultStart).Value;

        changed.Id.ShouldBe(EntryId.Value);
        changed.OwnerId.ShouldBe(Owner);
        changed.BucketId.ShouldBe(Cushion);
        changed.Limit.ShouldBe(Pln(5000.00m));
        changed.OccurredOn.ShouldBe(Today.AddDays(-3));
        changed.RecordedAt.ShouldBe(FakeClock.DefaultStart);
        changed.Note.ShouldBe("Goal");
        changed.Tags.ShouldBe(["house"]);
        changed.GroupId.ShouldBeNull();
        changed.SchemaVersion.ShouldBe(LimitChanged.CurrentSchemaVersion);
        changed.ShouldBeAssignableTo<IDefinitionEntry>();
    }

    [Fact]
    public void WithoutALimit_ItRemovesTheLimit_AndMayBeDatedToday() =>
        LimitChanged.Create(EntryId, Owner, Cushion, null, Today, Today, Info, FakeClock.DefaultStart).Value.Limit.ShouldBeNull();

    [Fact]
    public void ItCarriesTheGroupOfItsInfo()
    {
        var group = Guid.CreateVersion7();

        LimitChanged.Create(EntryId, Owner, Cushion, Pln(1m), Today, Today, new EntryInfo(null, [], EntrySource.Manual, group), FakeClock.DefaultStart)
            .Value.GroupId.ShouldBe(group);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ALimitThatIsNotAboveZero_Fails(int limit) =>
        LimitChanged.Create(EntryId, Owner, Cushion, Pln(limit), Today, Today, Info, FakeClock.DefaultStart)
            .ShouldFailWith(ErrorCodes.MoneyAmountNotPositive, ErrorKind.Validation);

    [Fact]
    public void ALimitInTheFuture_Fails_AndEveryBrokenRuleIsReported()
    {
        LimitChanged.Create(EntryId, Owner, Cushion, null, Today.AddDays(1), Today, Info, FakeClock.DefaultStart)
            .ShouldFailWith(BudgetErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);

        LimitChanged.Create(EntryId, Owner, Cushion, Pln(0m), Today.AddDays(1), Today, Info, FakeClock.DefaultStart)
            .Errors.Cast<AppError>().Select(error => error.Code).ShouldBe([ErrorCodes.MoneyAmountNotPositive, BudgetErrorCodes.EntryDateInFuture]);
    }

    [Fact]
    public void SameContent_ComparesTheBucketAndTheLimit_ButNotWhenItWasRecorded()
    {
        var changed = Create(Cushion, Pln(100m));

        changed.HasSameContent(LimitChanged.Create(EntryId, Owner, Cushion, Pln(100m), Today, Today, Info, FakeClock.DefaultStart.AddHours(1)).Value).ShouldBeTrue();
        changed.HasSameContent(Create(Holiday, Pln(100m))).ShouldBeFalse();
        changed.HasSameContent(Create(Cushion, Pln(100.01m))).ShouldBeFalse();
        changed.HasSameContent(Create(Cushion, null)).ShouldBeFalse();
        Create(Cushion, null).HasSameContent(Create(Cushion, null)).ShouldBeTrue();
        changed.HasSameContent(LimitChanged.Create(EntryId, Owner, Cushion, Pln(100m), Today.AddDays(-1), Today, Info, FakeClock.DefaultStart).Value).ShouldBeFalse();
    }

    private static LimitChanged Create(BucketId bucket, Money? limit) =>
        LimitChanged.Create(EntryId, Owner, bucket, limit, Today, Today, Info, FakeClock.DefaultStart).Value;

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
