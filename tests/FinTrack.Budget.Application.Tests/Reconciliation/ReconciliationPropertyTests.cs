using CsCheck;
using FinTrack.Accounts.Application;
using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Reconciliation;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Application.Tests.Histories;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Reconciliation;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using FluentResults;
using AdjustmentDirection = FinTrack.Budget.Contracts.V1.Journal.AdjustmentDirection;

namespace FinTrack.Budget.Application.Tests.Reconciliation;

/// <summary>
/// The property of plan 2 step 4: after random histories in two currencies (buckets, accounts, opening balances, deposits, spends,
/// adjustments, transfers, borrows into a bucket and to the outside, repayments, recorded balances and reversals) run through the real
/// handlers (the accounts and their balances through the real Accounts handlers on the Accounts side, plan 2 step 17), and for a random day: a proposal that names <c>Unallocated</c> is accepted by the real <c>AddAdjustment</c> dated that day and
/// leaves the difference at zero; a decrease that does not name it is refused with <c>bucket.insufficient_funds</c>; no difference means no
/// proposal; a reason means neither a difference nor a proposal.
/// </summary>
public class ReconciliationPropertyTests
{
    private static readonly Currency[] Currencies = [Currency.Pln, Currency.Eur];

    // The fake clock starts at 2026-01-15 09:30 UTC; the owner is in Warsaw.
    private static readonly DateOnly Today = new(2026, 1, 15);

    private enum Kind
    {
        OpeningBalance,
        Deposit,
        Spend,
        AdjustUp,
        AdjustDown,
        Transfer,
        BorrowIntoBucket,
        BorrowOutside,
        Repay,
        Observe,
        Reverse,
    }

    private sealed record Operation(Kind Kind, int A, int B, long Units, int DaysBack, bool Unallocated, Guid IdSeed);

    // Recorded balances and money into buckets are drawn more often than the rest, so that most days have both sides.
    private static readonly Gen<Kind> Kinds = Gen.Frequency(
        (10, Gen.Enum<Kind>()),
        (6, Gen.Const(Kind.Observe)),
        (4, Gen.OneOf(Gen.Const(Kind.OpeningBalance), Gen.Const(Kind.Deposit), Gen.Const(Kind.AdjustUp))),
        (2, Gen.OneOf(Gen.Const(Kind.AdjustDown), Gen.Const(Kind.BorrowIntoBucket), Gen.Const(Kind.BorrowOutside), Gen.Const(Kind.Repay))));

    private static readonly Gen<Operation> Operations =
        Gen.Select(
            Gen.Select(Kinds, Gen.Int[0, 50], Gen.Int[0, 50], Gen.Long[1, 30_000], Gen.Int[0, 45], Gen.Bool,
                (kind, a, b, units, daysBack, unallocated) => (kind, a, b, units, daysBack, unallocated)),
            Gen.Guid,
            (parts, id) => new Operation(parts.kind, parts.a, parts.b, parts.units, parts.daysBack, parts.unallocated, id));

    private static readonly Gen<(Operation[] Operations, int AsOfBack)> Histories = Gen.Select(Operations.Array[1, 40], Gen.Int[0, 50], (operations, asOfBack) => (operations, asOfBack));

    [Fact]
    public void AProposalThatNamesUnallocated_IsAccepted_AndLeavesNoDifference() =>
        Histories.Sample(history =>
        {
            var run = new Run();
            run.Play(history.Operations);
            run.CheckProposals(Today.AddDays(-history.AsOfBack));
        });

    [Fact]
    public void Histories_ReachEveryKindOfAnswer()
    {
        var seen = new HashSet<string>();

        Histories.Sample(
            history =>
            {
                var run = new Run();
                run.Play(history.Operations);
                var kinds = run.CheckProposals(Today.AddDays(-history.AsOfBack));

                // CsCheck runs samples on several threads.
                lock (seen)
                {
                    seen.UnionWith(kinds);
                }
            },
            iter: 300);

        seen.ShouldBe(["BalanceMissing", "NoDifference", "Increase", "DecreasePreselected", "DecreaseNotPreselected", "MixedDates"], ignoreOrder: true);
    }

    /// <summary>One owner's history, run through the real handlers against <see cref="InMemoryBudget"/> and its Accounts side.</summary>
    private sealed class Run
    {
        private readonly InMemoryBudget budget = new();
        private readonly FakeClock clock = new();
        private readonly FakeOwnerContext owner = new();

        public Run()
        {
            Send(new SaveOwnerSettings(Currency.Pln, "Europe/Warsaw", "pl-PL")).IsSuccess.ShouldBeTrue();

            // Two buckets in PLN and one in EUR, two accounts in PLN and one in EUR, so that most histories have something on both sides.
            Send(new CreateBucket(Guid.CreateVersion7(), "Main", Currency.Pln, BucketKind.Savings, null)).IsSuccess.ShouldBeTrue();
            Send(new CreateBucket(Guid.CreateVersion7(), "Trip", Currency.Pln, BucketKind.Savings, null)).IsSuccess.ShouldBeTrue();
            Send(new CreateBucket(Guid.CreateVersion7(), "Euro", Currency.Eur, BucketKind.Savings, null)).IsSuccess.ShouldBeTrue();
            Send(new CreateAccount(Guid.CreateVersion7(), "Bank", Currency.Pln, AccountKind.Bank)).IsSuccess.ShouldBeTrue();
            Send(new CreateAccount(Guid.CreateVersion7(), "Cash", Currency.Pln, AccountKind.Cash)).IsSuccess.ShouldBeTrue();
            Send(new CreateAccount(Guid.CreateVersion7(), "Euro account", Currency.Eur, AccountKind.Bank)).IsSuccess.ShouldBeTrue();
        }

        public void Play(IEnumerable<Operation> operations)
        {
            foreach (var operation in operations)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                if (Interpret(operation) is { } command)
                {
                    Send(command);
                }
            }
        }

        // Checks the property for the day and answers which kinds of rows were seen (for the coverage test).
        public HashSet<string> CheckProposals(DateOnly asOf)
        {
            var seen = new HashSet<string>();
            var rows = Reconcile(asOf);

            foreach (var row in rows)
            {
                if (row.Reason is not null)
                {
                    row.Difference.ShouldBeNull();
                    row.ProposedAdjustment.ShouldBeNull();
                    seen.Add(row.Reason == Domain.BudgetErrorCodes.ReconciliationNoAccounts ? "NoAccounts" : "BalanceMissing");
                    row.Reason.ShouldBeOneOf(Domain.BudgetErrorCodes.ReconciliationNoAccounts, Domain.BudgetErrorCodes.ReconciliationBalanceMissing);
                    continue;
                }

                if (row.MixedDates)
                {
                    seen.Add("MixedDates");
                }

                var difference = row.Difference.ShouldNotBeNull();
                if (difference.Amount == 0m)
                {
                    row.ProposedAdjustment.ShouldBeNull();
                    seen.Add("NoDifference");
                    continue;
                }

                var proposal = row.ProposedAdjustment.ShouldNotBeNull();
                proposal.Amount.Amount.ShouldBe(Math.Abs(difference.Amount));
                proposal.Amount.Currency.ShouldBe(row.Currency);
                proposal.Direction.ShouldBe(difference.Amount > 0m ? AdjustmentDirection.Increase : AdjustmentDirection.Decrease);

                var adjustment = new AddAdjustment(
                    Guid.CreateVersion7(clock.UtcNow), proposal.Amount, proposal.Direction, asOf, BucketId: null, Unallocated: row.Currency, "Reconciliation", []);

                if (proposal.Unallocated is { } named)
                {
                    named.ShouldBe(row.Currency);
                    seen.Add(proposal.Direction == AdjustmentDirection.Increase ? "Increase" : "DecreasePreselected");

                    clock.Advance(TimeSpan.FromSeconds(1));
                    var written = Send(adjustment);
                    written.IsSuccess.ShouldBeTrue($"the proposal {proposal} of {row.Currency} was refused: {string.Join(", ", written.Errors.Select(error => error.Message))}");

                    var after = Reconcile(asOf).Single(candidate => candidate.Currency == row.Currency);
                    after.Reason.ShouldBeNull();
                    after.Difference.ShouldBe(Money.Zero(row.Currency));
                    after.ProposedAdjustment.ShouldBeNull();
                    seen.Add("NoDifference");
                }
                else
                {
                    // Only a decrease is ever left without a bucket, and it would be refused (also when Unallocated does not exist yet).
                    proposal.Direction.ShouldBe(AdjustmentDirection.Decrease);
                    seen.Add("DecreaseNotPreselected");

                    var before = budget.Journal.Count;
                    clock.Advance(TimeSpan.FromSeconds(1));
                    var refused = Send(adjustment);
                    refused.IsFailed.ShouldBeTrue($"the decrease {proposal} of {row.Currency} was not preselected but is accepted");
                    refused.Errors.ShouldHaveSingleItem().Message.ShouldBe(Domain.BudgetErrorCodes.BucketInsufficientFunds);
                    budget.Journal.Count.ShouldBe(before);
                }
            }

            return seen;
        }

        // Time moves on before every reading, as it does between two requests: an entry recorded in the very same millisecond would be ordered
        // by its random ID against the trial entry, which no real second request can do (the write path has the same tie).
        private IReadOnlyList<ReconciliationDto> Reconcile(DateOnly asOf)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return new GetReconciliationHandler(new BudgetStateLoader(budget, budget), clock, budget.Accounts)
                .Handle(new GetReconciliation(asOf), TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult().Value;
        }

        private object? Interpret(Operation operation)
        {
            var id = Version7(operation.IdSeed);
            var occurredOn = Today.AddDays(-operation.DaysBack);
            var active = budget.Buckets.Where(bucket => bucket.Status == Domain.Buckets.BucketStatus.Active).ToList();
            var amountUnits = operation.Units / 100m;

            switch (operation.Kind)
            {
                case Kind.OpeningBalance or Kind.Deposit or Kind.Spend or Kind.AdjustUp or Kind.AdjustDown:
                    var target = Target(operation.Unallocated, operation.A, active);
                    var amount = Money.From(operation.Kind == Kind.Spend ? Cents(operation.Units / 10) : amountUnits, target.Currency);
                    return operation.Kind switch
                    {
                        Kind.OpeningBalance => new AddOpeningBalance(id, amount, occurredOn, target.BucketId, target.Unallocated, null, []),
                        Kind.Deposit => new AddDeposit(id, amount, occurredOn, target.BucketId, target.Unallocated, null, []),
                        Kind.Spend => new AddSpend(id, amount, occurredOn, target.BucketId, target.Unallocated, null, []),
                        _ => new AddAdjustment(id, amount, operation.Kind == Kind.AdjustUp ? AdjustmentDirection.Increase : AdjustmentDirection.Decrease,
                            occurredOn, target.BucketId, target.Unallocated, "Recount", []),
                    };

                case Kind.Transfer:
                    var from = Target(operation.Unallocated && operation.A % 2 == 0, operation.A, active);
                    var to = Target(operation.Unallocated && operation.A % 2 == 1, operation.B, active.Where(bucket => bucket.Currency == from.Currency).ToList(), from.Currency);
                    var moved = Money.From(Cents(operation.Units / 5), from.Currency);
                    return new AddTransfer(id, moved, moved, null, occurredOn, from.BucketId, from.Unallocated, to.BucketId, to.Unallocated, null, []);

                case Kind.BorrowIntoBucket or Kind.BorrowOutside:
                    var lenders = active.Where(bucket => bucket.Kind == Domain.Buckets.BucketKind.Savings && bucket.SystemRole == Domain.Buckets.BucketSystemRole.None).ToList();
                    if (lenders.Count == 0)
                    {
                        return null;
                    }

                    var lender = lenders[operation.A % lenders.Count];
                    var principal = Money.From(Cents(operation.Units / 5), lender.Currency);
                    var others = active.Where(bucket => bucket.Currency == lender.Currency && bucket.Id != lender.Id).ToList();
                    return operation.Kind == Kind.BorrowIntoBucket && others.Count > 0
                        ? new AddBorrow(id, lender.Id, principal, occurredOn, others[operation.B % others.Count].Id, null, null, [])
                        : operation.Unallocated && operation.Kind == Kind.BorrowIntoBucket
                            ? new AddBorrow(id, lender.Id, principal, occurredOn, null, lender.Currency, null, [])
                            : new AddBorrow(id, lender.Id, principal, occurredOn, null, null, null, []);

                case Kind.Repay:
                    var open = BudgetState.Replay(budget.Buckets, budget.Journal, Today).Loans.Where(loan => loan.Status == LoanStatus.Open).ToList();
                    if (open.Count == 0)
                    {
                        return null;
                    }

                    var loan = open[operation.A % open.Count];
                    var borrow = budget.Journal.OfType<Borrow>().Single(candidate => candidate.LoanId == loan.LoanId);
                    var paid = Math.Min(Cents(operation.Units / 10), loan.Outstanding.Amount);
                    return new AddRepayment(
                        id, borrow.Id, Money.From(paid, loan.Outstanding.Currency), occurredOn < borrow.OccurredOn ? borrow.OccurredOn : occurredOn, null, null, null, []);

                case Kind.Observe:
                    var accounts = budget.Accounts.Accounts;
                    if (accounts.Count == 0)
                    {
                        return null;
                    }

                    var account = accounts[operation.A % accounts.Count];
                    return new RecordAccountBalances(null, occurredOn, null, [], [new AccountBalanceLine(id, account.Id, Money.From(amountUnits, account.Currency))]);

                default:
                    // Budget's entries and the recorded balances, each reversed in its own ledger.
                    List<Guid> budgetEntries = [.. budget.Journal.Where(entry => entry is not Reversal).Select(entry => entry.Id)];
                    List<Guid> observations = [.. budget.Accounts.Journal.OfType<FinTrack.Accounts.Domain.Journal.BalanceObserved>().Select(entry => entry.Id)];
                    var count = budgetEntries.Count + observations.Count;
                    if (count == 0)
                    {
                        return null;
                    }

                    var index = operation.A % count;
                    return index < budgetEntries.Count
                        ? new ReverseEntry(id, budgetEntries[index], Today, null, [])
                        : new ReverseBalanceObservation(id, observations[index - budgetEntries.Count], Today, null, []);
            }
        }

        // Whole cents, at least one.
        private static decimal Cents(long units) => Math.Max(1L, units) / 100m;

        private static (Guid? BucketId, Currency? Unallocated, Currency Currency) Target(
            bool unallocated, int index, List<Domain.Buckets.Bucket> active, Currency? currency = null)
        {
            if (unallocated || active.Count == 0)
            {
                var chosen = currency ?? Currencies[index % Currencies.Length];
                return (null, chosen, chosen);
            }

            var bucket = active[index % active.Count];
            return (bucket.Id, null, bucket.Currency);
        }

        // A version 7 UUID derived from a generated GUID, so a failing case can be replayed from its seed.
        private static Guid Version7(Guid seed)
        {
            var bytes = seed.ToByteArray(bigEndian: true);
            bytes[6] = (byte)((bytes[6] & 0x0F) | 0x70);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes, bigEndian: true);
        }

        private Result Send(object command)
        {
            var loader = new BudgetStateLoader(budget, budget);
            var writer = new JournalWriter(loader, budget, owner, clock);
            var entries = new BucketEntryWriter(loader, budget, owner, clock);
            var cancellation = TestContext.Current.CancellationToken;
            var accounts = budget.Accounts;
            var accountsLoader = new AccountsStateLoader(accounts, accounts);
            var accountsWriter = new AccountsJournalWriter(accountsLoader, accounts, owner, clock, accounts);

            return (command switch
            {
                SaveOwnerSettings save => new SaveOwnerSettingsHandler(loader, budget, owner, clock).Handle(save, cancellation),
                CreateBucket create => new CreateBucketHandler(loader, budget, owner).Handle(create, cancellation),
                CreateAccount create => new CreateAccountHandler(accountsLoader, accounts, owner).Handle(create, cancellation),
                AddOpeningBalance opening => new AddOpeningBalanceHandler(entries).Handle(opening, cancellation),
                AddDeposit deposit => new AddDepositHandler(entries).Handle(deposit, cancellation),
                AddSpend spend => new AddSpendHandler(entries).Handle(spend, cancellation),
                AddAdjustment adjustment => new AddAdjustmentHandler(entries).Handle(adjustment, cancellation),
                AddTransfer transfer => new AddTransferHandler(writer).Handle(transfer, cancellation),
                AddBorrow borrow => new AddBorrowHandler(writer).Handle(borrow, cancellation),
                AddRepayment repayment => new AddRepaymentHandler(writer).Handle(repayment, cancellation),
                RecordAccountBalances balances => new RecordAccountBalancesHandler(accountsWriter).Handle(balances, cancellation),
                ReverseBalanceObservation reverse => new ReverseBalanceObservationHandler(accountsWriter).Handle(reverse, cancellation),
                ReverseEntry reverse => new ReverseEntryHandler(writer, new JournalEntryDependencies()).Handle(reverse, cancellation),
                _ => throw new InvalidOperationException($"Unknown command {command.GetType().Name}."),
            }).AsTask().GetAwaiter().GetResult();
        }
    }
}
