using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Accounts.Application.Tests.Journal;

/// <summary>
/// <see cref="AccountsJournalWriter"/> with several entries in one command (plan 1b B15), against in-memory fakes: the guards for a
/// command that the validators should have stopped (a bug when they are reached), the repeat check over every entry ID and the group,
/// the same as Budget's <c>JournalWriterGroupTests</c>.
/// </summary>
public class AccountsJournalWriterGroupTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);

    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeAccountsStore store;
    private readonly FakeClock clock = new();
    private readonly Guid account = Guid.CreateVersion7();
    private readonly Guid group = Guid.CreateVersion7();

    public AccountsJournalWriterGroupTests()
    {
        ledger = new FakeLedger(log);
        store = new FakeAccountsStore(log);
        store.Accounts.Add(StoredAccounts.Of(account, "Main bank", Currency.Pln));
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NoEntry_Throws() =>
        (await Should.ThrowAsync<ArgumentException>(() => Write(group))).ParamName.ShouldBe("entryIds");

    [Fact]
    public async Task TheSameEntryIdTwice_Throws() =>
        (await Should.ThrowAsync<ArgumentException>(() => Write(group, Id(1), Id(1)))).ParamName.ShouldBe("entryIds");

    [Fact]
    public async Task SeveralEntriesWithoutAGroup_Throw() =>
        (await Should.ThrowAsync<ArgumentException>(() => Write(null, Id(1), Id(2)))).ParamName.ShouldBe("groupId");

    [Fact]
    public async Task DraftWhoseEntriesDoNotMatchTheIds_Throws() =>
        await Should.ThrowAsync<InvalidOperationException>(() => Writer().WriteAsync(
            [Id(1), Id(2)], group, context => Draft(context, [Id(2), Id(1)]), Cancellation).AsTask());

    [Fact]
    public async Task DraftWhoseSecondEntryDoesNotMatchItsId_Throws() =>
        await Should.ThrowAsync<InvalidOperationException>(() => Writer().WriteAsync(
            [Id(1), Id(2)], group, context => Draft(context, [Id(1), Id(3)]), Cancellation).AsTask());

    [Fact]
    public async Task DraftWithoutTheCommandsGroup_Throws() =>
        await Should.ThrowAsync<InvalidOperationException>(() => Writer().WriteAsync(
            [Id(1), Id(2)], group, context => Draft(context, [Id(1), Id(2)], Guid.CreateVersion7()), Cancellation).AsTask());

    [Fact]
    public async Task Group_IsWrittenOnce_InOneCommit_EveryEntryCarryingTheGroup()
    {
        (await Write(group, Id(1), Id(2))).IsSuccess.ShouldBeTrue();

        var commit = ledger.Commits.ShouldHaveSingleItem();
        commit.Appends.Select(entry => entry.Id).ShouldBe([Id(1), Id(2)]);
        commit.Appends.Cast<AccountsJournalEntry>().ShouldAllBe(entry => entry.GroupId == group);
    }

    [Fact]
    public async Task RepeatOfTheGroup_SucceedsAndWritesNothing()
    {
        await WriteAndStore(group, Id(1), Id(2));

        (await Write(group, Id(1), Id(2))).IsSuccess.ShouldBeTrue();

        ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task EntryWrittenAlone_RepeatedInAGroup_IsIdReused()
    {
        await WriteAndStore(null, Id(1));

        (await Write(group, Id(1), Id(2))).ShouldFailWith(AccountsErrorCodes.EntryIdReused, ErrorKind.Conflict);

        ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GroupThatExtendsAStoredPart_IsIdReused()
    {
        await WriteAndStore(group, Id(1));

        (await Write(group, Id(1), Id(2))).ShouldFailWith(AccountsErrorCodes.EntryIdReused, ErrorKind.Conflict);

        ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task PartOfAStoredGroup_IsIdReused()
    {
        await WriteAndStore(group, Id(1), Id(2));

        (await Write(group, Id(1))).ShouldFailWith(AccountsErrorCodes.EntryIdReused, ErrorKind.Conflict);

        ledger.Commits.Count.ShouldBe(1);
    }

    [Fact]
    public async Task NewEntriesInAStoredGroup_AreIdReused()
    {
        await WriteAndStore(group, Id(1), Id(2));

        (await Write(group, Id(3), Id(4))).ShouldFailWith(AccountsErrorCodes.EntryIdReused, ErrorKind.Conflict);

        ledger.Commits.Count.ShouldBe(1);
    }

    private static Guid Id(int number) => Guid.Parse($"0193a1b2-c3d4-7e5f-8a9b-{number:D12}");

    private Task<Result> Write(Guid? groupId, params Guid[] ids) =>
        Writer().WriteAsync(ids, groupId, context => Draft(context, ids), Cancellation).AsTask();

    private async Task WriteAndStore(Guid? groupId, params Guid[] ids)
    {
        (await Write(groupId, ids)).IsSuccess.ShouldBeTrue();
        store.Journal.AddRange(ledger.Commits[^1].Appends.Cast<AccountsJournalEntry>());
    }

    private AccountsJournalWriter Writer() =>
        new(new AccountsStateLoader(ledger, store), ledger, new FakeOwnerContext(), clock, new FakeOwnerSettingsSender(log));

    private Result<AccountsDraft> Draft(AccountsWriteContext context, IReadOnlyList<Guid> ids, Guid? groupId = null)
    {
        var info = new EntryInfo(null, [], EntrySource.Manual, groupId ?? context.GroupId);
        var found = context.State.FindAccount(account)!;
        IReadOnlyList<Result<AccountsJournalEntry>> entries =
        [
            .. ids.Select(id => BalanceObserved.Create(JournalEntryId.From(id), context.Owner, found, Money.From(100m, Currency.Pln), Today, context.Today, info, context.Now)
                .Map(entry => (AccountsJournalEntry)entry)),
        ];
        return new AccountsDraft(entries, Result.Ok());
    }
}
