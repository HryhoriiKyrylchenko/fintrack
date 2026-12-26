using FinTrack.Shared.Kernel.Journal;

namespace FinTrack.Shared.Tests.Journal;

public class JournalEntryIdTests
{
    private static readonly Guid SomeGuid = Guid.Parse("0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b");

    [Fact]
    public void From_KeepsTheValue() => JournalEntryId.From(SomeGuid).Value.ShouldBe(SomeGuid);

    [Fact]
    public void From_EmptyGuid_Throws() =>
        Should.Throw<ArgumentException>(() => JournalEntryId.From(Guid.Empty)).ParamName.ShouldBe("value");

    [Fact]
    public void Equality_IsByValue()
    {
        JournalEntryId.From(SomeGuid).ShouldBe(JournalEntryId.From(SomeGuid));
        JournalEntryId.From(SomeGuid).ShouldNotBe(JournalEntryId.From(Guid.CreateVersion7()));
    }

    [Fact]
    public void ToString_IsTheGuid() => JournalEntryId.From(SomeGuid).ToString().ShouldBe("0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b");
}
