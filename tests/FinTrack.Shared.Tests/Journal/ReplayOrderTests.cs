using CsCheck;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;

namespace FinTrack.Shared.Tests.Journal;

/// <summary>
/// The replay order of every context's journal (ARCHITECTURE 4.2): business date, then recorded time, then the ID
/// compared by its big-endian bytes, as MongoDB sorts stored UUIDs. Tested here, in the kernel, with a minimal entry.
/// </summary>
public class ReplayOrderTests
{
    private static readonly OwnerId Owner = OwnerId.From(Guid.Parse("0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b"));
    private static readonly DateOnly Day = new(2026, 1, 15);
    private static readonly DateTimeOffset Recorded = new(2026, 1, 15, 9, 30, 0, TimeSpan.Zero);

    // The first byte decides in big-endian order; in the framework's mixed-endian order the first four bytes are
    // reversed, so the two ID forms below come out the other way round.
    private static readonly Guid LowId = Guid.Parse("00000001-0000-7000-8000-000000000000");
    private static readonly Guid HighId = Guid.Parse("01000000-0000-7000-8000-000000000000");

    public static TheoryData<string> DecidedBy => ["date", "recorded", "id"];

    [Fact]
    public void CompareIds_ComparesTheBigEndianBytes()
    {
        ReplayOrder.CompareIds(LowId, HighId).ShouldBeLessThan(0);
        ReplayOrder.CompareIds(HighId, LowId).ShouldBeGreaterThan(0);
        ReplayOrder.CompareIds(LowId, LowId).ShouldBe(0);
    }

    [Fact]
    public void CompareIds_AgreesWithTheTextForm_OfAnyTwoIds() =>
        Gen.Guid.Select(Gen.Guid).Sample((first, second) =>
            Math.Sign(ReplayOrder.CompareIds(first, second))
                .ShouldBe(Math.Sign(string.CompareOrdinal(first.ToString(), second.ToString()))),
            iter: 2_000);

    [Theory]
    [MemberData(nameof(DecidedBy))]
    public void ThePosition_FollowsTheReplayOrder_ForEveryOperator(string decidedBy)
    {
        var (earlier, later) = Pair(decidedBy);

        earlier.CompareTo(later).ShouldBeLessThan(0);
        later.CompareTo(earlier).ShouldBeGreaterThan(0);

        (earlier < later).ShouldBeTrue();
        (later > earlier).ShouldBeTrue();
        (earlier <= later).ShouldBeTrue();
        (later >= earlier).ShouldBeTrue();

        (later < earlier).ShouldBeFalse();
        (earlier > later).ShouldBeFalse();
        (later <= earlier).ShouldBeFalse();
        (earlier >= later).ShouldBeFalse();
    }

    [Fact]
    public void ThePosition_IsEqualToAnotherWithTheSameParts_ForEveryOperator()
    {
        var position = new ReplayPosition(Day, Recorded, LowId);
        var same = new ReplayPosition(Day, Recorded, LowId);

        position.CompareTo(same).ShouldBe(0);
        (position < same).ShouldBeFalse();
        (position > same).ShouldBeFalse();
        (position <= same).ShouldBeTrue();
        (position >= same).ShouldBeTrue();
    }

    [Fact]
    public void ThePositionOfAnEntry_IsItsDateRecordedTimeAndId()
    {
        var entry = Entry(Day, Recorded, LowId);

        ReplayPosition.Of(entry).ShouldBe(new ReplayPosition(Day, Recorded, LowId));
        Should.Throw<ArgumentNullException>(() => ReplayPosition.Of(null!));
    }

    [Theory]
    [MemberData(nameof(DecidedBy))]
    public void TheComparer_OrdersTwoEntries_LikeTheirPositions(string decidedBy)
    {
        var (earlier, later) = Pair(decidedBy);
        var first = Entry(earlier.OccurredOn, earlier.RecordedAt, earlier.Id);
        var second = Entry(later.OccurredOn, later.RecordedAt, later.Id);

        ReplayOrder.Instance.Compare(first, second).ShouldBeLessThan(0);
        ReplayOrder.Instance.Compare(second, first).ShouldBeGreaterThan(0);
    }

    [Fact]
    public void TheComparer_TreatsTheSameEntryAndTwoMissingEntriesAsEqual()
    {
        var entry = Entry(Day, Recorded, LowId);

        ReplayOrder.Instance.Compare(entry, entry).ShouldBe(0);
        ReplayOrder.Instance.Compare(null, null).ShouldBe(0);
    }

    [Fact]
    public void TheComparer_RefusesOneMissingEntry_OnEitherSide()
    {
        var entry = Entry(Day, Recorded, LowId);

        Should.Throw<ArgumentNullException>(() => ReplayOrder.Instance.Compare(null, entry));
        Should.Throw<ArgumentNullException>(() => ReplayOrder.Instance.Compare(entry, null));
    }

    [Fact]
    public void Sort_PutsTheEntriesInReplayOrder_AndLeavesTheInputAlone()
    {
        var third = Entry(Day.AddDays(1), Recorded.AddHours(-1), LowId);
        var second = Entry(Day, Recorded.AddMinutes(1), LowId);
        var firstById = Entry(Day, Recorded, LowId);
        var secondById = Entry(Day, Recorded, HighId);
        TestJournalEntry[] input = [third, secondById, second, firstById];

        var sorted = ReplayOrder.Sort(input);

        sorted.ShouldBe([firstById, secondById, second, third]);
        input.ShouldBe([third, secondById, second, firstById]);
        Should.Throw<ArgumentNullException>(() => ReplayOrder.Sort<TestJournalEntry>(null!));
    }

    [Fact]
    public void Sort_AgreesWithTheOrderOfTheKeysTakenApart()
    {
        var days = Gen.Int[0, 2].Select(offset => Day.AddDays(offset));
        var times = Gen.Int[0, 2].Select(offset => Recorded.AddMinutes(offset));
        Guid[] knownIds = [LowId, HighId, Guid.Parse("00000001-0000-7000-8000-000000000001")];
        var ids = Gen.Int[0, knownIds.Length - 1].Select(index => knownIds[index]);
        var entries = Gen.Select(days, times, ids, (day, time, id) => Entry(day, time, id)).List[0, 20];

        entries.Sample(list =>
        {
            var expected = list
                .OrderBy(entry => entry.OccurredOn)
                .ThenBy(entry => entry.RecordedAt)
                .ThenBy(entry => entry.Id.ToString(), StringComparer.Ordinal)
                .ToList();

            ReplayOrder.Sort(list).Select(ReplayPosition.Of).ShouldBe(expected.Select(ReplayPosition.Of));
        });
    }

    private static (ReplayPosition Earlier, ReplayPosition Later) Pair(string decidedBy) => decidedBy switch
    {
        // The earlier position loses on every later part, so only the deciding part tells them apart.
        "date" => (new ReplayPosition(Day, Recorded, HighId), new ReplayPosition(Day.AddDays(1), Recorded.AddDays(-5), LowId)),
        "recorded" => (new ReplayPosition(Day, Recorded, HighId), new ReplayPosition(Day, Recorded.AddMilliseconds(1), LowId)),
        _ => (new ReplayPosition(Day, Recorded, LowId), new ReplayPosition(Day, Recorded, HighId)),
    };

    private static TestJournalEntry Entry(DateOnly day, DateTimeOffset recordedAt, Guid id) => new(id, Owner, 1, recordedAt, day);
}

internal sealed record TestJournalEntry(Guid Id, OwnerId OwnerId, int SchemaVersion, DateTimeOffset RecordedAt, DateOnly OccurredOn) : IJournalEntry;
