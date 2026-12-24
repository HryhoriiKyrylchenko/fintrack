using CsCheck;
using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Accounts.Domain.State;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using FluentResults;
using Contract = FinTrack.Accounts.Contracts.V1;

namespace FinTrack.Accounts.Application.Tests.Histories;

/// <summary>
/// The model test of the Accounts context (plan 2 step 16, decided point 5), built like <c>BudgetModelTests</c>: random histories of every
/// Accounts command (<c>CreateAccount</c>, <c>RenameAccount</c>, <c>SetAccountPurpose</c>, <c>ArchiveAccount</c>, <c>UnarchiveAccount</c>,
/// <c>RecordAccountBalances</c>, <c>ReverseBalanceObservation</c>, and repeats of earlier commands) for two owners, run through the real
/// handlers against an in-memory store per owner; now and then an owner has no settings, and now and then a command names the other
/// owner's account or entry. After every command: an account's balance on any day equals a walk of the effective observations that does not
/// use <see cref="AccountsState"/>; no balance is negative; an archived account's latest balance is zero or absent; active names are unique
/// without regard to case; a repeated command writes nothing and succeeds, or is <c>account.id_reused</c> after a rename (invariant 13); a
/// refused command writes nothing; the other owner's documents are untouched; and <c>GetAccounts</c>, <c>GetAccountBalanceHistory</c> and
/// <c>GetAccountBalancesOn</c> agree with the walk. A fixed history proves that the model can have every command accepted and refused.
/// </summary>
public class AccountsModelTests
{
    private static readonly Currency[] Currencies = [Currency.Pln, Currency.Eur, Currency.Usd];

    // The fake clock starts at 2026-01-15 09:30 UTC; both owners are in Warsaw.
    private static readonly DateOnly Today = new(2026, 1, 15);

    private static readonly OwnerId First = FakeOwnerContext.Owner;
    private static readonly OwnerId Second = OwnerId.From(Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002"));

    private enum Kind
    {
        CreateAccount,
        RenameAccount,
        SetAccountPurpose,
        ArchiveAccount,
        UnarchiveAccount,
        RecordAccountBalances,
        ReverseBalanceObservation,
        Repeat,
    }

    /// <summary>
    /// One generated operation; its numbers are interpreted against the owner's state when it runs. A negative <c>DaysBack</c> dates the
    /// entry tomorrow, which every entry type must reject; <c>NoSettings</c> runs the command while the owner has no settings.
    /// </summary>
    private sealed record Operation(Kind Kind, bool SecondOwner, int A, int B, long Units, int DaysBack, int Fee, bool Pick, bool NoSettings, Guid IdSeed);

    // Every kind; accounts are created and balances recorded somewhat more often, so the other commands have something to work on.
    private static readonly Gen<Kind> Kinds = Gen.Frequency(
        (10, Gen.Enum<Kind>()),
        (3, Gen.OneOf(Gen.Const(Kind.CreateAccount), Gen.Const(Kind.RecordAccountBalances))),
        (1, Gen.Const(Kind.ReverseBalanceObservation)));

    private static readonly Gen<Operation> Operations =
        Gen.Select(
            Gen.Select(Kinds, Gen.Int[0, 3].Select(owner => owner == 0), Gen.Int[0, 50], Gen.Int[0, 50], Gen.Long[1, 30_000], Gen.Int[-1, 30], Gen.Int[0, 3], Gen.Bool,
                (kind, second, a, b, units, daysBack, fee, pick) => (kind, second, a, b, units, daysBack, fee, pick)),
            Gen.Int[0, 19].Select(roll => roll == 0),
            Gen.Guid,
            (parts, noSettings, id) => new Operation(parts.kind, parts.second, parts.a, parts.b, parts.units, parts.daysBack, parts.fee, parts.pick, noSettings, id));

    private static readonly Gen<Operation[]> Histories = Operations.Array[1, 50];

    // 400 histories: the 100 that CsCheck runs by default, and the 300 that the coverage check below ran before it got a fixed history.
    [Fact]
    public void EveryInvariantHolds_AfterAnyHistory() =>
        Histories.Sample(
            operations =>
            {
                var run = new ModelRun();
                foreach (var operation in operations)
                {
                    run.Execute(operation);
                }
            },
            iter: 400);

    // A fixed history, not random ones: every kind is accepted, and every kind that can break a rule is refused with the code named here,
    // on every run and whatever CsCheck_Time says. A new kind needs a step of each sort. It proves that the model can send a command
    // that is accepted and one that is refused; the weights of Kinds decide how often the random histories do.
    [Fact]
    public void Histories_ExerciseEveryCommand_BothAcceptedAndRejected()
    {
        var accepted = new HashSet<Kind>();
        var rejected = new HashSet<Kind>();

        var run = new ModelRun();
        foreach (var (index, step) in FixedHistory.Index())
        {
            var version = run.FirstOwnerVersion;
            var result = run.Execute(step.Operation with { IdSeed = new Guid(index + 1, 0, 0, new byte[8]) });

            var because = $"step {index + 1} ({step.Operation.Kind})";
            result.Errors.Select(error => error.Message).ShouldBe(step.RefusedWith is { } code ? [code] : [], because);

            // An accepted step must write, or it would prove nothing (setting a value again succeeds too); a repeat never does.
            var writes = result.IsSuccess && step.Operation.Kind != Kind.Repeat;
            run.FirstOwnerVersion.ShouldBe(version + (writes ? 1 : 0), because);
            (result.IsSuccess ? accepted : rejected).Add(step.Operation.Kind);
        }

        accepted.ShouldBe(Enum.GetValues<Kind>(), ignoreOrder: true);
        rejected.ShouldBe(Enum.GetValues<Kind>().Where(kind => kind != Kind.Repeat), ignoreOrder: true);
    }

    /// <summary>One operation of the fixed history, and the only error code it is refused with (null when it is accepted).</summary>
    private sealed record Step(Operation Operation, string? RefusedWith);

    private static Step Accepted(Kind kind, int a = 0, int b = 0, long units = 20_000, int daysBack = 0) =>
        new(new Operation(kind, SecondOwner: false, a, b, units, daysBack, Fee: 0, Pick: false, NoSettings: false, Guid.Empty), null);

    private static Step Refused(Kind kind, string code, int a = 0, int b = 0, long units = 20_000, int daysBack = 0) =>
        new(new Operation(kind, SecondOwner: false, a, b, units, daysBack, Fee: 0, Pick: false, NoSettings: false, Guid.Empty), code);

    // The first owner's; what the numbers mean for each kind is in ModelRun.Interpret. Here a picks an account or an entry in the order they
    // were made, and b a name ("Account b").
    private static readonly Step[] FixedHistory =
    [
        Accepted(Kind.CreateAccount, b: 0),
        Refused(Kind.CreateAccount, AccountsErrorCodes.AccountNameTaken, b: 0),
        Accepted(Kind.CreateAccount, b: 1),
        Accepted(Kind.RenameAccount, a: 0, b: 2),
        Refused(Kind.RenameAccount, AccountsErrorCodes.AccountNameTaken, a: 0, b: 1),
        // From Spending (even units) to Savings (odd).
        Accepted(Kind.SetAccountPurpose, a: 0, units: 1),
        // These units record two balances: 200.00 on the first account and zero on the second.
        Accepted(Kind.RecordAccountBalances),
        // One balance only (units a multiple of 3): the code is given once per line.
        Refused(Kind.RecordAccountBalances, AccountsErrorCodes.EntryDateInFuture, units: 30_000, daysBack: -1),
        Refused(Kind.ArchiveAccount, AccountsErrorCodes.AccountNotEmpty, a: 0),
        Accepted(Kind.ArchiveAccount, a: 1),
        Refused(Kind.SetAccountPurpose, AccountsErrorCodes.AccountArchived, a: 1, units: 1),
        // The archived account's name is taken, then given back.
        Accepted(Kind.RenameAccount, a: 0, b: 1),
        Refused(Kind.UnarchiveAccount, AccountsErrorCodes.AccountNameTaken, a: 1),
        Accepted(Kind.RenameAccount, a: 0, b: 0),
        Accepted(Kind.UnarchiveAccount, a: 1),
        Accepted(Kind.ReverseBalanceObservation, a: 0),
        Refused(Kind.ReverseBalanceObservation, AccountsErrorCodes.EntryAlreadyReversed, a: 0),
        // The third accepted command that can be repeated: the recorded balances.
        Accepted(Kind.Repeat, a: 2),
    ];

    /// <summary>Two owners' histories, each run through the real handlers against its own <see cref="InMemoryAccounts"/>.</summary>
    private sealed class ModelRun
    {
        private readonly FakeClock clock = new();
        private readonly Owner first = new(First);
        private readonly Owner second = new(Second);

        public long FirstOwnerVersion => first.Store.Version;

        public Result Execute(Operation operation)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            var (owner, other) = operation.SecondOwner ? (second, first) : (first, second);
            var command = Interpret(operation, owner, other);

            // Only the very command object taken from the history is a repeat (commands are records, so an equal new command is not);
            // with nothing to repeat, the model creates an account instead.
            var isRepeat = operation.Kind == Kind.Repeat && owner.Succeeded.Exists(earlier => ReferenceEquals(earlier, command));

            var version = owner.Store.Version;
            var journal = owner.Store.Journal.ToList();
            var accounts = owner.Store.Accounts.ToList();
            var otherVersion = other.Store.Version;
            var otherJournal = other.Store.Journal.ToList();
            var otherAccounts = other.Store.Accounts.ToList();

            owner.Settings.Settings = operation.NoSettings ? null : FakeOwnerSettingsSender.Warsaw;
            var result = owner.Send(command, clock);
            owner.Settings.Settings = FakeOwnerSettingsSender.Warsaw;

            if (isRepeat)
            {
                // Invariant 13: a repeated command never writes. It succeeds, except an account's creation repeated after the account was
                // renamed (its values differ now: account.id_reused), and a command that needs settings while there are none.
                owner.Store.Version.ShouldBe(version, "a repeat wrote something");
                if (command is CreateAccount create
                    && accounts.Single(account => account.Id == create.Id) is var stored
                    && (stored.Name != create.Name || stored.Purpose.ToString() != create.Purpose.ToString()))
                {
                    result.Errors.ShouldHaveSingleItem().Message.ShouldBe(AccountsErrorCodes.AccountIdReused);
                }
                else if (operation.NoSettings && command is RecordAccountBalances or ReverseBalanceObservation)
                {
                    result.Errors.ShouldHaveSingleItem().Message.ShouldBe(AccountsErrorCodes.SettingsNotFound);
                }
                else
                {
                    result.IsSuccess.ShouldBeTrue($"a repeat of {command.GetType().Name} failed: {string.Join(", ", result.Errors.Select(error => error.Message))}");
                }
            }
            else if (result.IsFailed)
            {
                // A refused command writes nothing.
                owner.Store.Version.ShouldBe(version);
                owner.Store.Journal.ShouldBe(journal);
                owner.Store.Accounts.ShouldBe(accounts);
            }
            else
            {
                owner.Succeeded.Add(command);

                // A rename to the current name and a purpose set to the current one succeed and write nothing; any other change writes once.
                var changed = command switch
                {
                    RenameAccount rename => accounts.Single(account => account.Id == rename.Id).Name != rename.Name,
                    SetAccountPurpose purpose => accounts.Single(account => account.Id == purpose.Id).Purpose.ToString() != purpose.Purpose.ToString(),
                    _ => (bool?)null,
                };
                if (changed is { } wrote)
                {
                    owner.Store.Version.ShouldBe(wrote ? version + 1 : version, $"{command.GetType().Name} {(wrote ? "did not write" : "wrote without a change")}");
                }
            }

            // The other owner's documents are untouched, whatever the command named.
            other.Store.Version.ShouldBe(otherVersion);
            other.Store.Journal.ShouldBe(otherJournal);
            other.Store.Accounts.ShouldBe(otherAccounts);

            Check(owner, other);
            return result;
        }

        // The checks of every step, against a walk that does not use AccountsState: an account's balance on a day is its effective
        // observation (not reversed, not a reversal) latest in replay order dated on or before it.
        private void Check(Owner owner, Owner other)
        {
            var journal = owner.Store.Journal;
            var reversed = journal.OfType<Reversal>().Select(reversal => reversal.ReversedEntryId.Value).ToHashSet();
            var effective = ReplayOrder.Sort(journal.OfType<BalanceObserved>().Where(observed => !reversed.Contains(observed.Id)));
            journal.OfType<BalanceObserved>().ShouldAllBe(observed => observed.Balance.Amount >= 0m && observed.OwnerId == owner.Id);
            journal.OfType<Reversal>().Select(reversal => reversal.ReversedEntryId.Value).Distinct().Count().ShouldBe(reversed.Count, "an entry reversed twice");

            BalanceObserved? Walk(Account account, DateOnly day) =>
                effective.LastOrDefault(observed => observed.AccountId == account.AccountId && observed.OccurredOn <= day);

            var state = AccountsState.Replay(owner.Store.Journal);
            var days = effective.SelectMany(observed => new[] { observed.OccurredOn, observed.OccurredOn.AddDays(-1) })
                .Append(Today)
                .Append(Today.AddDays(7))
                .Distinct()
                .ToList();
            foreach (var account in owner.Store.Accounts)
            {
                account.OwnerId.ShouldBe(owner.Id);
                effective.Where(observed => observed.AccountId == account.AccountId).ShouldAllBe(observed => observed.Balance.Currency == account.Currency);
                foreach (var day in days)
                {
                    var expected = Walk(account, day);
                    state.AccountBalanceOn(account.AccountId, day).ShouldBe(
                        expected is null ? null : new ObservedBalance(account.AccountId, expected.Balance, expected.OccurredOn), $"account {account.Id} on {day}");
                }

                if (account.Status == AccountStatus.Archived)
                {
                    (Walk(account, Today)?.Balance.Amount ?? 0m).ShouldBe(0m, $"archived account {account.Id} holds a balance");
                }
            }

            owner.Store.Accounts.Where(account => account.Status == AccountStatus.Active)
                .GroupBy(account => account.Name.ToUpperInvariant())
                .ShouldAllBe(group => group.Count() == 1);

            var created = owner.Store.Accounts.OrderBy(account => account.CreatedAt).ThenBy(account => account.Id).ToList();
            var loader = new AccountsStateLoader(owner.Store, owner.Store);
            var token = TestContext.Current.CancellationToken;

            // GetAccounts: as created, with today's balance; the default leaves archived accounts out.
            var listed = Run(new GetAccountsHandler(loader, owner.Settings, clock).Handle(new Contract.GetAccounts(IncludeArchived: true), token));
            listed.Select(dto => dto.Id).ShouldBe(created.Select(account => account.Id));
            foreach (var (dto, account) in listed.Zip(created))
            {
                var expected = Walk(account, Today);
                (dto.Name, dto.Currency, dto.Status.ToString(), dto.Kind.ToString(), dto.Purpose.ToString())
                    .ShouldBe((account.Name, account.Currency, account.Status.ToString(), account.Kind.ToString(), account.Purpose.ToString()));
                dto.LatestBalance.ShouldBe(expected?.Balance);
                dto.LatestBalanceOn.ShouldBe(expected?.OccurredOn);
            }

            Run(new GetAccountsHandler(loader, owner.Settings, clock).Handle(new Contract.GetAccounts(), token)).Select(dto => dto.Id)
                .ShouldBe(created.Where(account => account.Status == AccountStatus.Active).Select(account => account.Id));

            // GetAccountBalancesOn: every account, as created, with its balance on the day.
            foreach (var day in days)
            {
                var on = Run(new GetAccountBalancesOnHandler(loader).Handle(new Contract.GetAccountBalancesOn(day), token));
                on.Select(dto => dto.AccountId).ShouldBe(created.Select(account => account.Id));
                foreach (var (dto, account) in on.Zip(created))
                {
                    var expected = Walk(account, day);
                    (dto.Balance, dto.ObservedOn).ShouldBe((expected?.Balance, expected?.OccurredOn), $"account {account.Id} on {day}");
                    (dto.Name, dto.Currency, dto.Status.ToString(), dto.Purpose.ToString()).ShouldBe((account.Name, account.Currency, account.Status.ToString(), account.Purpose.ToString()));
                }
            }

            // GetAccountBalanceHistory: every observation of the account, reversed ones included, newest first, with its reversal.
            var reversals = journal.OfType<Reversal>().ToDictionary(reversal => reversal.ReversedEntryId.Value, reversal => reversal.Id);
            var history = new GetAccountBalanceHistoryHandler(loader);
            foreach (var account in owner.Store.Accounts)
            {
                var rows = Run(history.Handle(new Contract.GetAccountBalanceHistory(account.Id), token));
                var expected = ReplayOrder.Sort(journal.OfType<BalanceObserved>().Where(observed => observed.AccountId == account.AccountId)).Reverse().ToList();
                rows.Select(row => (row.Id, row.Balance, row.ObservedOn)).ShouldBe(expected.Select(observed => (observed.Id, observed.Balance, observed.OccurredOn)));
                rows.Select(row => row.ReversedBy).ShouldBe(expected.Select(observed => reversals.TryGetValue(observed.Id, out var reversal) ? reversal : (Guid?)null));
            }

            // The other owner's accounts are not found.
            foreach (var account in other.Store.Accounts)
            {
                history.Handle(new Contract.GetAccountBalanceHistory(account.Id), token).AsTask().GetAwaiter().GetResult()
                    .Errors.ShouldHaveSingleItem().Message.ShouldBe(AccountsErrorCodes.AccountNotFound);
            }
        }

        private static T Run<T>(ValueTask<Result<T>> query)
        {
            var result = query.AsTask().GetAwaiter().GetResult();
            result.IsSuccess.ShouldBeTrue(string.Join(", ", result.Errors.Select(error => error.Message)));
            return result.Value;
        }

        private static object Interpret(Operation operation, Owner owner, Owner other)
        {
            var id = Version7(operation.IdSeed);
            var occurredOn = Today.AddDays(-operation.DaysBack);
            var accounts = owner.Store.Accounts;

            // Usually an account of the owner; Fee 3 names an unknown one (B even) or the other owner's (B odd).
            Guid AnyAccount(IReadOnlyList<Account> candidates)
            {
                if (operation.Fee == 3 || candidates.Count == 0)
                {
                    return operation.B % 2 == 1 && other.Store.Accounts.Count > 0
                        ? other.Store.Accounts[operation.A % other.Store.Accounts.Count].Id
                        : Guid.CreateVersion7();
                }

                return candidates[operation.A % candidates.Count].Id;
            }

            switch (operation.Kind)
            {
                case Kind.CreateAccount:
                    // Four names, so a name is often taken (and free again once its account is archived).
                    var kind = (operation.A % 3) switch
                    {
                        0 => Contract.AccountKind.Bank,
                        1 => Contract.AccountKind.Cash,
                        _ => Contract.AccountKind.Other,
                    };
                    return new CreateAccount(id, $"Account {operation.B % 4}", Currencies[operation.A % 3], kind, PurposeOf(operation.Units));

                case Kind.RenameAccount:
                    // Any account, archived ones included (refused); the name may be taken.
                    return new RenameAccount(AnyAccount(accounts), $"Account {operation.B % 4}");

                case Kind.SetAccountPurpose:
                    // Any account (archived and unknown ones refused, the current purpose a no-op).
                    return new SetAccountPurpose(AnyAccount(accounts), PurposeOf(operation.Units));

                case Kind.ArchiveAccount:
                    // When picked, an active account whose latest balance is zero or none, so archiving succeeds often enough to matter;
                    // otherwise any account (a non-zero balance is refused).
                    var state = AccountsState.Replay(owner.Store.Journal);
                    var empty = accounts.Where(account => account.Status == AccountStatus.Active
                        && state.AccountBalanceOn(account.AccountId, Today) is not { Balance.Amount: not 0m }).ToList();
                    return new ArchiveAccount(operation.Pick && empty.Count > 0 && operation.Fee < 3 ? empty[operation.A % empty.Count].Id : AnyAccount(accounts));

                case Kind.UnarchiveAccount:
                    // When picked, an archived account (its name may have been taken again); otherwise any account.
                    var archived = accounts.Where(account => account.Status == AccountStatus.Archived).ToList();
                    return new UnarchiveAccount(operation.Pick && archived.Count > 0 && operation.Fee < 3 ? archived[operation.A % archived.Count].Id : AnyAccount(accounts));

                case Kind.RecordAccountBalances:
                    return Balances(operation, owner, other, occurredOn);

                case Kind.ReverseBalanceObservation:
                    // Usually (Fee 0 to 2) one of the owner's entries, reversals and reversed entries included (refused); Fee 3 an
                    // unknown entry (B even) or one of the other owner's (B odd).
                    var entries = owner.Store.Journal;
                    var target = operation.Fee < 3 && entries.Count > 0 ? entries[operation.A % entries.Count].Id
                        : operation.B % 2 == 1 && other.Store.Journal.Count > 0 ? other.Store.Journal[operation.A % other.Store.Journal.Count].Id
                        : Guid.CreateVersion7();
                    return new ReverseBalanceObservation(id, target, occurredOn, operation.Pick ? "Typo" : null, []);

                default:
                    // A repeat of an earlier successful command of the owner that has a client ID.
                    var repeatable = owner.Succeeded.Where(command => command is CreateAccount or RecordAccountBalances or ReverseBalanceObservation).ToList();
                    return repeatable.Count == 0
                        ? new CreateAccount(id, "Repeatable", Currency.Pln, Contract.AccountKind.Bank)
                        : repeatable[operation.A % repeatable.Count];
            }
        }

        private static Contract.AccountPurpose PurposeOf(long units) => units % 2 == 0 ? Contract.AccountPurpose.Spending : Contract.AccountPurpose.Savings;

        // Recorded balances: one to three different accounts, usually (Fee 0 to 2) active ones in their currencies; Fee 3 takes any
        // account (archived ones too, refused), adds an unknown one (B even) or one of the other owner's (B odd), and names another
        // currency when A is odd. A third of the balances are zero, so accounts can be archived after them. A single line has a group
        // when picked; several lines always have one (the handler runs without the validator, which requires it).
        private static RecordAccountBalances Balances(Operation operation, Owner owner, Owner other, DateOnly occurredOn)
        {
            var candidates = operation.Fee < 3 ? owner.Store.Accounts.Where(account => account.Status == AccountStatus.Active).ToList() : [.. owner.Store.Accounts];
            var count = Math.Min(1 + (int)(operation.Units % 3), Math.Max(1, candidates.Count));
            var targets = new List<(Guid Account, Currency Currency)>();
            for (var index = 0; index < count && candidates.Count > 0; index++)
            {
                var account = candidates[(operation.A + index) % candidates.Count];
                if (!targets.Exists(target => target.Account == account.Id))
                {
                    targets.Add((account.Id, account.Currency));
                }
            }

            if (targets.Count == 0 || operation.Fee == 3)
            {
                var foreign = operation.B % 2 == 1 && other.Store.Accounts.Count > 0 ? other.Store.Accounts[operation.A % other.Store.Accounts.Count] : null;
                targets.Add(foreign is null ? (Guid.CreateVersion7(), Currencies[operation.A % 3]) : (foreign.Id, foreign.Currency));
            }

            var lines = targets.Select((target, index) =>
            {
                var currency = operation.Fee == 3 && operation.A % 2 == 1 ? Currencies[(Array.IndexOf(Currencies, target.Currency) + 1) % 3] : target.Currency;
                var amount = (operation.Units + index) % 3 == 0 ? 0m : ((operation.Units * (index + 1)) % 30_000) / 100m;
                return new AccountBalanceLine(Derived(operation.IdSeed, (byte)(2 + index)), target.Account, Money.From(amount, currency));
            }).ToList();
            Guid? group = lines.Count > 1 || operation.Pick ? Derived(operation.IdSeed, 1) : null;
            return new RecordAccountBalances(group, occurredOn, null, [], lines);
        }

        // Another version 7 UUID from the same seed (a line, a group), different from the command's own ID.
        private static Guid Derived(Guid seed, byte salt)
        {
            var bytes = seed.ToByteArray(bigEndian: true);
            bytes[0] ^= salt;
            bytes[15] ^= salt;
            return Version7(new Guid(bytes, bigEndian: true));
        }

        // A version 7 UUID derived from a generated GUID, so a failing case can be replayed from its seed.
        private static Guid Version7(Guid seed)
        {
            var bytes = seed.ToByteArray(bigEndian: true);
            bytes[6] = (byte)((bytes[6] & 0x0F) | 0x70);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes, bigEndian: true);
        }
    }

    /// <summary>One owner: its store, its settings, and the commands it had accepted.</summary>
    private sealed class Owner(OwnerId id)
    {
        public OwnerId Id { get; } = id;

        public InMemoryAccounts Store { get; } = new(id);

        public FakeOwnerSettingsSender Settings { get; } = new();

        public List<object> Succeeded { get; } = [];

        public Result Send(object command, FakeClock clock)
        {
            var loader = new AccountsStateLoader(Store, Store);
            var owner = new FakeOwnerContext(Id);
            var writer = new AccountsJournalWriter(loader, Store, owner, clock, Settings);
            var cancellation = TestContext.Current.CancellationToken;

            return (command switch
            {
                CreateAccount create => new CreateAccountHandler(loader, Store, owner).Handle(create, cancellation),
                RenameAccount rename => new RenameAccountHandler(loader, Store).Handle(rename, cancellation),
                SetAccountPurpose purpose => new SetAccountPurposeHandler(loader, Store).Handle(purpose, cancellation),
                ArchiveAccount archive => new ArchiveAccountHandler(loader, Store, Settings, clock).Handle(archive, cancellation),
                UnarchiveAccount unarchive => new UnarchiveAccountHandler(loader, Store).Handle(unarchive, cancellation),
                RecordAccountBalances balances => new RecordAccountBalancesHandler(writer).Handle(balances, cancellation),
                ReverseBalanceObservation reverse => new ReverseBalanceObservationHandler(writer).Handle(reverse, cancellation),
                _ => throw new InvalidOperationException($"Unknown command {command.GetType().Name}."),
            }).AsTask().GetAwaiter().GetResult();
        }
    }
}
