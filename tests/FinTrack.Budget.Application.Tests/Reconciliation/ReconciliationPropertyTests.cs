using System.Text.Json;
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
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using FluentResults;
using AdjustmentDirection = FinTrack.Budget.Contracts.V1.Journal.AdjustmentDirection;

namespace FinTrack.Budget.Application.Tests.Reconciliation;

/// <summary>
/// The properties of <c>GetReconciliation</c> (plan 2 steps 4 and 21): after random histories in two currencies (buckets, accounts, opening
/// balances, deposits, spends, adjustments, transfers, borrows into a bucket and to the outside, repayments, recorded balances, reversals,
/// home accounts and account purposes) run through the real handlers of both contexts (plan 2 step 17), and for a random day:
/// without home accounts and spending accounts the answer is step 4's (<see cref="Step4ReconciliationHandler"/>); a preselected proposal, of
/// a group or of the rest, is accepted by the real <c>AddAdjustment</c> dated that day, leaves that part without a difference and changes no
/// other part; and a decrease left without a bucket although there is only one candidate is refused there with
/// <c>bucket.insufficient_funds</c>.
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
        Link,
        Purpose,
    }

    private sealed record Operation(Kind Kind, int A, int B, long Units, int DaysBack, bool Unallocated, Guid IdSeed);

    // Recorded balances and money into buckets are drawn more often than the rest, so that most days have both sides.
    private static Gen<Kind> Kinds(bool linked)
    {
        var any = Gen.Enum<Kind>().Where(kind => linked || (kind != Kind.Link && kind != Kind.Purpose));
        var observe = Gen.Const(Kind.Observe);
        var money = Gen.OneOf(Gen.Const(Kind.OpeningBalance), Gen.Const(Kind.Deposit), Gen.Const(Kind.AdjustUp));
        var other = Gen.OneOf(Gen.Const(Kind.AdjustDown), Gen.Const(Kind.BorrowIntoBucket), Gen.Const(Kind.BorrowOutside), Gen.Const(Kind.Repay));

        return linked
            ? Gen.Frequency((10, any), (6, observe), (4, money), (2, other), (6, Gen.Const(Kind.Link)), (2, Gen.Const(Kind.Purpose)))
            : Gen.Frequency((10, any), (6, observe), (4, money), (2, other));
    }

    private static Gen<Operation> Operations(bool linked) =>
        Gen.Select(
            Gen.Select(Kinds(linked), Gen.Int[0, 50], Gen.Int[0, 50], Gen.Long[1, 30_000], Gen.Int[0, 45], Gen.Bool,
                (kind, a, b, units, daysBack, unallocated) => (kind, a, b, units, daysBack, unallocated)),
            Gen.Guid,
            (parts, id) => new Operation(parts.kind, parts.a, parts.b, parts.units, parts.daysBack, parts.unallocated, id));

    private static readonly Gen<(Operation[] Operations, int AsOfBack)> LinkedHistories =
        Gen.Select(Operations(linked: true).Array[1, 40], Gen.Int[0, 50], (operations, asOfBack) => (operations, asOfBack));

    // Without home accounts and spending accounts. Sometimes no account in EUR, so that a currency without any is compared too.
    private static readonly Gen<(Operation[] Operations, int AsOfBack, bool EuroAccount)> PlainHistories =
        Gen.Select(Operations(linked: false).Array[1, 40], Gen.Int[0, 50], Gen.Int[0, 4], (operations, asOfBack, euro) => (operations, asOfBack, euro != 0));

    [Fact]
    public void WithoutHomeAccountsAndSpendingAccounts_TheAnswerIsStep4s() =>
        PlainHistories.Sample(history =>
        {
            var run = new Run(history.EuroAccount);
            run.Play(history.Operations);
            run.CheckAgainstStep4(Today.AddDays(-history.AsOfBack));
        });

    [Fact]
    public void PlainHistories_ReachEveryKindOfAnswerOfStep4()
    {
        var seen = new HashSet<string>();

        PlainHistories.Sample(
            history =>
            {
                var run = new Run(history.EuroAccount);
                run.Play(history.Operations);
                var kinds = run.CheckAgainstStep4(Today.AddDays(-history.AsOfBack));
                lock (seen)
                {
                    seen.UnionWith(kinds);
                }
            },
            iter: 2000);

        seen.ShouldBe(["BalanceMissing", "NoAccounts", "NoDifference", "Increase", "DecreasePreselected", "DecreaseNotPreselected"], ignoreOrder: true);
    }

    [Fact]
    public void APreselectedProposal_IsAccepted_SettlesItsPart_AndChangesNoOther() =>
        LinkedHistories.Sample(history =>
        {
            var run = new Run();
            run.Play(history.Operations);
            run.CheckProposals(Today.AddDays(-history.AsOfBack));
        });

    [Fact]
    public void Histories_ReachEveryKindOfAnswer()
    {
        var seen = new HashSet<string>();

        LinkedHistories.Sample(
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
            iter: 2000);

        seen.ShouldBe(
            [
                "BalanceMissing", "NoAccounts", "NoDifference", "Increase", "DecreasePreselected", "DecreaseNotPreselected", "MixedDates",
                "GroupIncrease", "GroupDecreasePreselected", "GroupDecreaseNotPreselected", "Unbudgeted", "RestWithUnallocatedInAGroup",
            ],
            ignoreOrder: true);
    }

    /// <summary>One owner's history, run through the real handlers against <see cref="InMemoryBudget"/> and its Accounts side.</summary>
    private sealed class Run
    {
        private readonly InMemoryBudget budget = new();
        private readonly FakeClock clock = new();
        private readonly FakeOwnerContext owner = new();

        public Run(bool euroAccount = true)
        {
            Send(new SaveOwnerSettings(Currency.Pln, "Europe/Warsaw", "pl-PL")).IsSuccess.ShouldBeTrue();

            // Two buckets in PLN and one in EUR, two accounts in PLN and one in EUR, so that most histories have something on both sides.
            Send(new CreateBucket(Guid.CreateVersion7(), "Main", Currency.Pln, BucketKind.Savings, null)).IsSuccess.ShouldBeTrue();
            Send(new CreateBucket(Guid.CreateVersion7(), "Trip", Currency.Pln, BucketKind.Savings, null)).IsSuccess.ShouldBeTrue();
            Send(new CreateBucket(Guid.CreateVersion7(), "Euro", Currency.Eur, BucketKind.Savings, null)).IsSuccess.ShouldBeTrue();
            Send(new CreateAccount(Guid.CreateVersion7(), "Bank", Currency.Pln, AccountKind.Bank)).IsSuccess.ShouldBeTrue();
            Send(new CreateAccount(Guid.CreateVersion7(), "Cash", Currency.Pln, AccountKind.Cash)).IsSuccess.ShouldBeTrue();
            if (euroAccount)
            {
                Send(new CreateAccount(Guid.CreateVersion7(), "Euro account", Currency.Eur, AccountKind.Bank)).IsSuccess.ShouldBeTrue();
            }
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

        // Compares the answer for the day, then again after each preselected proposal is written: random amounts almost never settle a
        // currency by themselves. Answers which kinds of answers were seen (for the coverage test).
        public HashSet<string> CheckAgainstStep4(DateOnly asOf)
        {
            var rows = CompareWithStep4(asOf);
            HashSet<string> seen = [.. rows.Select(KindOf)];
            while (Parts(rows).FirstOrDefault(part => part.Proposal.Unallocated is not null) is { } next)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                Send(Adjustment(next, asOf, null, next.Proposal.Unallocated)).IsSuccess.ShouldBeTrue();
                rows = CompareWithStep4(asOf);
                rows.Single(row => row.Currency == next.Currency).Difference.ShouldBe(Money.Zero(next.Currency));
                seen.UnionWith(rows.Select(KindOf));
            }

            return seen;
        }

        private IReadOnlyList<ReconciliationDto> CompareWithStep4(DateOnly asOf)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            var cancellation = TestContext.Current.CancellationToken;
            var loader = new BudgetStateLoader(budget, budget);
            var query = new GetReconciliation(asOf);
            var expected = new Step4ReconciliationHandler(loader, clock, budget.Accounts).Handle(query, cancellation).AsTask().GetAwaiter().GetResult().Value;
            var actual = new GetReconciliationHandler(loader, clock, budget.Accounts).Handle(query, cancellation).AsTask().GetAwaiter().GetResult().Value;

            Json(actual).ShouldBe(Json(expected));
            foreach (var row in actual)
            {
                row.Unbudgeted.ShouldBe(Money.Zero(row.Currency));
                row.Groups.ShouldBeEmpty();
            }

            return actual;
        }

        private static string KindOf(ReconciliationDto row) => row switch
        {
            { Reason: Domain.BudgetErrorCodes.ReconciliationNoAccounts } => "NoAccounts",
            { Reason: not null } => "BalanceMissing",
            { ProposedAdjustment: null } => "NoDifference",
            { ProposedAdjustment.Direction: AdjustmentDirection.Increase } => "Increase",
            { ProposedAdjustment.Unallocated: not null } => "DecreasePreselected",
            _ => "DecreaseNotPreselected",
        };

        // Checks the answer for the day, writes every preselected proposal and tries the decreases left without a bucket. Answers which
        // kinds of answers were seen (for the coverage test).
        public HashSet<string> CheckProposals(DateOnly asOf)
        {
            var seen = new HashSet<string>();
            var rows = Reconcile(asOf);
            foreach (var row in rows)
            {
                CheckRow(row, asOf, seen);
            }

            // One preselected proposal at a time: each is written and the next one is read from the new answer.
            while (Parts(rows).FirstOrDefault(part => part.Proposal.Unallocated is not null || part.Proposal.BucketId is not null) is { } next)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                var written = Send(Adjustment(next, asOf, next.Proposal.BucketId, next.Proposal.Unallocated));
                written.IsSuccess.ShouldBeTrue($"the proposal {next.Proposal} was refused: {string.Join(", ", written.Errors.Select(error => error.Message))}");

                var after = Reconcile(asOf);

                // An increase on a missing Unallocated creates it, in the rest.
                var created = next.Group is null && next.Proposal.Unallocated is { } currency
                    ? budget.Buckets.Single(bucket => bucket.Currency == currency && bucket.SystemRole == Domain.Buckets.BucketSystemRole.Unallocated).Id
                    : (Guid?)null;
                Json(after).ShouldBe(Json([.. rows.Select(row => row.Currency == next.Currency ? Settled(row, next, created) : row)]));
                rows = after;
            }

            foreach (var part in Parts(rows))
            {
                CheckNotPreselected(part, asOf, seen);
            }

            return seen;
        }

        // What every row says, before anything is written.
        private void CheckRow(ReconciliationDto row, DateOnly asOf, HashSet<string> seen)
        {
            CheckParts(row, asOf);

            (row.Difference is null).ShouldBe(row.Reason is not null);
            if (row.Reason is not null)
            {
                row.Reason.ShouldBeOneOf(Domain.BudgetErrorCodes.ReconciliationNoAccounts, Domain.BudgetErrorCodes.ReconciliationBalanceMissing);
                seen.Add(row.Reason == Domain.BudgetErrorCodes.ReconciliationNoAccounts ? "NoAccounts" : "BalanceMissing");
            }
            else
            {
                var held = row.Accounts.Sum(account => account.Balance?.Amount ?? 0m);
                (row.Difference!.Amount + row.Unbudgeted.Amount).ShouldBe(held - row.BucketsAvailable.Amount);
            }

            if (row.MixedDates)
            {
                seen.Add("MixedDates");
            }

            if (row.Unbudgeted.Amount > 0m)
            {
                seen.Add("Unbudgeted");
            }

            // The row's difference is the sum of the parts', so without the groups' it is the rest's, which the row's proposal settles.
            if (row.Difference is { } total)
            {
                CheckAmount(row.ProposedAdjustment, row.Groups.Aggregate(total, (left, group) => left - group.Difference.ShouldNotBeNull()));
                if (total.Amount == 0m)
                {
                    seen.Add("NoDifference");
                }
            }

            var unallocated = Unallocated(row.Currency);
            var grouped = unallocated is not null && row.Groups.Any(group => group.BucketIds.Contains(unallocated.Id));
            if (row.ProposedAdjustment is { } rest)
            {
                rest.BucketId.ShouldBeNull();
                rest.Amount.Currency.ShouldBe(row.Currency);
                if (grouped)
                {
                    rest.Unallocated.ShouldBeNull();
                }
                else if (rest.Direction == AdjustmentDirection.Increase)
                {
                    rest.Unallocated.ShouldBe(row.Currency);
                    seen.Add("Increase");
                }
                else if (rest.Unallocated is not null)
                {
                    seen.Add("DecreasePreselected");
                }
            }

            foreach (var group in row.Groups)
            {
                if (group.Difference is null)
                {
                    group.Reason.ShouldBe(Domain.BudgetErrorCodes.ReconciliationBalanceMissing);
                    group.ProposedAdjustment.ShouldBeNull();
                    continue;
                }

                CheckAmount(group.ProposedAdjustment, group.Difference);
                if (group.ProposedAdjustment is not { } proposal)
                {
                    continue;
                }

                var candidate = Candidate(group);
                if (proposal.Unallocated is not null)
                {
                    proposal.BucketId.ShouldBeNull();
                    candidate.ShouldNotBeNull().Id.ShouldBe(unallocated.ShouldNotBeNull().Id);
                }

                if (proposal.BucketId is { } named)
                {
                    candidate.ShouldNotBeNull().Id.ShouldBe(named);
                    candidate.SystemRole.ShouldBe(Domain.Buckets.BucketSystemRole.None);
                }

                var preselected = proposal.Unallocated is not null || proposal.BucketId is not null;
                if (proposal.Direction == AdjustmentDirection.Increase)
                {
                    preselected.ShouldBe(candidate is not null);
                    if (preselected)
                    {
                        seen.Add("GroupIncrease");
                    }
                }
                else if (preselected)
                {
                    seen.Add("GroupDecreasePreselected");
                }
            }
        }

        private void CheckNotPreselected(Part part, DateOnly asOf, HashSet<string> seen)
        {
            var unallocated = Unallocated(part.Currency);
            Guid? bucketId = null;
            Currency? currency = null;

            if (part.Group is { } index)
            {
                if (part.Proposal.Direction != AdjustmentDirection.Decrease || Candidate(part.Row.Groups[index]) is not { } candidate)
                {
                    return;
                }

                (bucketId, currency) = candidate.SystemRole == Domain.Buckets.BucketSystemRole.Unallocated
                    ? ((Guid?)null, candidate.Currency)
                    : (candidate.Id, (Currency?)null);
                seen.Add("GroupDecreaseNotPreselected");
            }
            else
            {
                if (unallocated is not null && part.Row.Groups.Any(group => group.BucketIds.Contains(unallocated.Id)))
                {
                    seen.Add("RestWithUnallocatedInAGroup");
                    return;
                }

                // Only a decrease is left without a bucket here, and it is refused also when Unallocated does not exist yet.
                part.Proposal.Direction.ShouldBe(AdjustmentDirection.Decrease);
                currency = part.Currency;
                seen.Add("DecreaseNotPreselected");
            }

            var before = budget.Journal.Count;
            clock.Advance(TimeSpan.FromSeconds(1));
            var refused = Send(Adjustment(part, asOf, bucketId, currency));
            refused.IsFailed.ShouldBeTrue($"the decrease {part.Proposal} was not preselected but is accepted");
            refused.Errors.ShouldHaveSingleItem().Message.ShouldBe(Domain.BudgetErrorCodes.BucketInsufficientFunds);
            budget.Journal.Count.ShouldBe(before);
        }

        // The group's Unallocated, otherwise its only bucket, when that takes an entry.
        private Domain.Buckets.Bucket? Candidate(ReconciliationGroupDto group)
        {
            var members = budget.Buckets.Where(bucket => group.BucketIds.Contains(bucket.Id)).ToList();
            var candidate = members.Find(bucket => bucket.SystemRole == Domain.Buckets.BucketSystemRole.Unallocated)
                ?? (members.Count == 1 ? members[0] : null);
            return candidate?.Status == Domain.Buckets.BucketStatus.Archived ? null : candidate;
        }

        private Domain.Buckets.Bucket? Unallocated(Currency currency) =>
            budget.Buckets.FirstOrDefault(bucket => bucket.SystemRole == Domain.Buckets.BucketSystemRole.Unallocated && bucket.Currency == currency);

        private static void CheckAmount(ProposedAdjustmentDto? proposal, Money difference)
        {
            if (difference.Amount == 0m)
            {
                proposal.ShouldBeNull();
                return;
            }

            proposal.ShouldNotBeNull().Amount.Amount.ShouldBe(Math.Abs(difference.Amount));
            proposal.Amount.Currency.ShouldBe(difference.Currency);
            proposal.Direction.ShouldBe(difference.Amount > 0m ? AdjustmentDirection.Increase : AdjustmentDirection.Decrease);
        }

        // Every counted bucket is in exactly one of the groups and the rest, every counted account in exactly one of the groups, the rest and
        // the unlinked spending accounts (which no part lists), and the row's difference is the sum of the parts'.
        private void CheckParts(ReconciliationDto row, DateOnly asOf)
        {
            var snapshot = new BudgetStateLoader(budget, budget).LoadAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult().Value;
            var state = snapshot.StateOn(asOf);
            var counted = snapshot.Buckets.Where(bucket => bucket.Currency == row.Currency && bucket.Kind == Domain.Buckets.BucketKind.Savings
                && (bucket.Status == Domain.Buckets.BucketStatus.Active || state.BalanceOf(bucket.BucketId).Available.Amount != 0m));
            row.Groups.SelectMany(group => group.BucketIds).Concat(row.Rest.BucketIds).ShouldBe(counted.Select(bucket => bucket.Id), ignoreOrder: true);
            row.Groups.Aggregate(row.Rest.BucketsAvailable, (sum, group) => sum + group.BucketsAvailable).ShouldBe(row.BucketsAvailable);

            var held = row.Groups.SelectMany(group => group.Accounts).Concat(row.Rest.Accounts).ToList();
            var ids = held.Select(account => account.AccountId).ToList();
            ids.ShouldBeUnique();
            ids.ShouldBeSubsetOf(row.Accounts.Select(account => account.AccountId).ToList());
            row.Accounts.Where(account => !ids.Contains(account.AccountId))
                .ShouldAllBe(account => account.Purpose == ReconciliationAccountPurpose.Spending);
            row.Rest.Accounts.ShouldAllBe(account => account.Purpose == ReconciliationAccountPurpose.Savings);

            (row.Rest.Difference is null).ShouldBe(row.Rest.Reason is not null);
            if (row.Difference is { } total)
            {
                row.Groups.Aggregate(row.Rest.Difference.ShouldNotBeNull(), (sum, group) => sum + group.Difference.ShouldNotBeNull()).ShouldBe(total);
            }
        }

        // Every proposal of the answer; Group is the group's position in its row, null for the rest.
        private static IEnumerable<Part> Parts(IReadOnlyList<ReconciliationDto> rows)
        {
            foreach (var row in rows)
            {
                if (row.ProposedAdjustment is { } rest)
                {
                    yield return new Part(row, null, rest);
                }

                for (var index = 0; index < row.Groups.Count; index++)
                {
                    if (row.Groups[index].ProposedAdjustment is { } proposal)
                    {
                        yield return new Part(row, index, proposal);
                    }
                }
            }
        }

        // The row as it must read once the part's proposal is written: that part has no difference, everything else is as it was.
        private static ReconciliationDto Settled(ReconciliationDto row, Part part, Guid? restUnallocated)
        {
            var signed = part.Proposal.Direction == AdjustmentDirection.Increase ? part.Proposal.Amount : -part.Proposal.Amount;
            var settled = row with
            {
                BucketsAvailable = row.BucketsAvailable + signed,
                Difference = row.Difference is null ? null : row.Difference - signed,
            };

            return part.Group is not { } index
                ? settled with
                {
                    ProposedAdjustment = null,
                    Rest = row.Rest with
                    {
                        BucketIds = restUnallocated is { } id ? [.. row.Rest.BucketIds.Append(id).Distinct().Order()] : row.Rest.BucketIds,
                        BucketsAvailable = row.Rest.BucketsAvailable + signed,
                        Difference = Money.Zero(row.Currency),
                    },
                }
                : settled with
                {
                    Groups =
                    [
                        .. row.Groups.Select((group, position) => position == index
                            ? group with { BucketsAvailable = group.BucketsAvailable + signed, Difference = Money.Zero(row.Currency), ProposedAdjustment = null }
                            : group),
                    ],
                };
        }

        private AddAdjustment Adjustment(Part part, DateOnly asOf, Guid? bucketId, Currency? unallocated) =>
            new(Guid.CreateVersion7(clock.UtcNow), part.Proposal.Amount, part.Proposal.Direction, asOf, bucketId, unallocated, "Reconciliation", []);

        private static string Json(IReadOnlyList<ReconciliationDto> rows) => JsonSerializer.Serialize(rows, FinTrackJson.Options);

        private sealed record Part(ReconciliationDto Row, int? Group, ProposedAdjustmentDto Proposal)
        {
            public Currency Currency => Row.Currency;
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

                case Kind.Link:
                    if (active.Count == 0)
                    {
                        return null;
                    }

                    var bucket = active[operation.A % active.Count];
                    var candidates = budget.Accounts.Accounts.Where(candidate => candidate.Currency == bucket.Currency).ToList();
                    var chosenSet = operation.B % (1 << candidates.Count);
                    return new SetBucketHomeAccounts(bucket.Id, [.. candidates.Where((_, index) => (chosenSet & (1 << index)) != 0).Select(candidate => candidate.Id)]);

                case Kind.Purpose:
                    var purposed = budget.Accounts.Accounts[operation.A % budget.Accounts.Accounts.Count];
                    return new SetAccountPurpose(purposed.Id, operation.B % 3 == 0 ? AccountPurpose.Savings : AccountPurpose.Spending);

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
                SetBucketHomeAccounts homes => new SetBucketHomeAccountsHandler(loader, budget, accounts).Handle(homes, cancellation),
                SetAccountPurpose purpose => new SetAccountPurposeHandler(accountsLoader, accounts).Handle(purpose, cancellation),
                RecordAccountBalances balances => new RecordAccountBalancesHandler(accountsWriter).Handle(balances, cancellation),
                ReverseBalanceObservation reverse => new ReverseBalanceObservationHandler(accountsWriter).Handle(reverse, cancellation),
                ReverseEntry reverse => new ReverseEntryHandler(writer, new JournalEntryDependencies()).Handle(reverse, cancellation),
                _ => throw new InvalidOperationException($"Unknown command {command.GetType().Name}."),
            }).AsTask().GetAwaiter().GetResult();
        }
    }
}
