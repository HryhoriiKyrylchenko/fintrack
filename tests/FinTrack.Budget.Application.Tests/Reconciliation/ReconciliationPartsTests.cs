using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Application.Reconciliation;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Shared.Kernel.Monetary;
using static FinTrack.Budget.Application.Tests.Reconciliation.ReconciliationPartsFixtures;

namespace FinTrack.Budget.Application.Tests.Reconciliation;

/// <summary>Hand-computed figures of <see cref="ReconciliationParts"/> (plan 2 step 21, C24): groups, the rest and unlinked spending accounts.</summary>
public class ReconciliationPartsTests
{
    [Fact]
    public void TwoBucketsSharingOneAccount_AreOneGroup()
    {
        var bank = Account(900m);
        var cushion = Savings(BucketGuid(1), 600m, [bank.AccountId]);
        var car = Savings(BucketGuid(2), 400m, [bank.AccountId]);

        var split = Split([cushion, car], [bank]);

        ShouldBePart(split.Groups.ShouldHaveSingleItem(), [cushion, car], [bank], available: 1000m, difference: -100m);
        ShouldBeEmptyRest(split);
        ShouldBeTotals(split, difference: -100m);
    }

    [Fact]
    public void OneBucketOverTwoAccounts_IsOneGroup()
    {
        var bank = Account(300m);
        var safe = Account(250m);
        var cushion = Savings(BucketGuid(1), 500m, [bank.AccountId, safe.AccountId]);

        var split = Split([cushion], [bank, safe]);

        ShouldBePart(split.Groups.ShouldHaveSingleItem(), [cushion], [bank, safe], available: 500m, difference: 50m);
        ShouldBeTotals(split, difference: 50m);
    }

    [Fact]
    public void AChain_IsOneGroup()
    {
        var x = Account(100m);
        var y = Account(200m);
        var first = Savings(BucketGuid(1), 70m, [x.AccountId]);
        var second = Savings(BucketGuid(2), 200m, [x.AccountId, y.AccountId]);

        var split = Split([first, second], [x, y]);

        ShouldBePart(split.Groups.ShouldHaveSingleItem(), [first, second], [x, y], available: 270m, difference: 30m);
    }

    [Fact]
    public void ABucketThatJoinsTwoEarlierOnes_MakesOneGroup_WithBucketsByIdAndAccountsAsGiven()
    {
        // The oldest and the second share nothing until the newest names both of their accounts.
        var x = Account(10m);
        var y = Account(20m);
        var oldest = Savings(BucketGuid(1), 1m, [x.AccountId]);
        var second = Savings(BucketGuid(2), 2m, [y.AccountId]);
        var joining = Savings(BucketGuid(3), 3m, [x.AccountId, y.AccountId]);

        var split = Split([joining, second, oldest], [y, x]);

        ShouldBePart(split.Groups.ShouldHaveSingleItem(), [oldest, second, joining], [y, x], available: 6m, difference: 24m);
    }

    [Fact]
    public void ASpendingHomeAccountWithASurplus_IsUnbudgeted_NotADifference()
    {
        var daily = Account(700m, AccountPurpose.Spending);
        var savings = Account(100m);
        var food = Savings(BucketGuid(1), 650m, [daily.AccountId, savings.AccountId]);

        var split = Split([food], [daily, savings]);

        ShouldBePart(split.Groups.ShouldHaveSingleItem(), [food], [daily, savings], available: 650m, difference: 0m, unbudgeted: 150m);
        ShouldBeTotals(split, difference: 0m, unbudgeted: 150m);
    }

    [Fact]
    public void ASpendingHomeAccountWithAShortfall_IsADifference()
    {
        var daily = Account(500m, AccountPurpose.Spending);
        var food = Savings(BucketGuid(1), 650m, [daily.AccountId]);

        var split = Split([food], [daily]);

        ShouldBePart(split.Groups.ShouldHaveSingleItem(), [food], [daily], available: 650m, difference: -150m);
        ShouldBeTotals(split, difference: -150m);
    }

    [Fact]
    public void AnUnlinkedSpendingAccount_IsWhollyUnbudgeted()
    {
        var bank = Account(400m);
        var cash = Account(80m, AccountPurpose.Spending);
        var main = Savings(BucketGuid(1), 390m, []);

        var split = Split([main], [bank, cash]);

        split.Groups.ShouldBeEmpty();
        ShouldBePart(split.Rest, [main], [bank], available: 390m, difference: 10m);
        split.UnlinkedSpending.ShouldBe([cash]);
        ShouldBeTotals(split, difference: 10m, unbudgeted: 80m);
    }

    [Fact]
    public void AnArchivedHomeAccountThatHeldMoney_IsCountedInTheGroup()
    {
        var old = Account(60m, status: AccountStatus.Archived);
        var main = Savings(BucketGuid(1), 60m, [old.AccountId]);

        var split = Split([main], [old]);

        ShouldBePart(split.Groups.ShouldHaveSingleItem(), [main], [old], available: 60m, difference: 0m);
    }

    [Fact]
    public void AnUncountedHomeAccount_LinksNothing()
    {
        // The archived account that held nothing on the day is not among the counted ones: the bucket is in the rest.
        var bank = Account(100m);
        var gone = Guid.CreateVersion7();
        var main = Savings(BucketGuid(1), 70m, [gone]);
        var trip = Savings(BucketGuid(2), 40m, [gone]);

        var split = Split([main, trip], [bank]);

        split.Groups.ShouldBeEmpty();
        ShouldBePart(split.Rest, [main, trip], [bank], available: 110m, difference: -10m);
    }

    [Fact]
    public void AnUncountedHomeAccountSharedByTwoGroups_DoesNotJoinThem()
    {
        var x = Account(100m);
        var y = Account(50m);
        var gone = Guid.CreateVersion7();
        var first = Savings(BucketGuid(1), 70m, [x.AccountId, gone]);
        var second = Savings(BucketGuid(2), 60m, [y.AccountId, gone]);

        var split = Split([first, second], [x, y]);

        split.Groups.Count.ShouldBe(2);
        ShouldBePart(split.Groups[0], [first], [x], available: 70m, difference: 30m);
        ShouldBePart(split.Groups[1], [second], [y], available: 60m, difference: -10m);
    }

    [Fact]
    public void AnAccountNamedOnlyByAnUncountedBucket_IsInTheRest_OrUnlinkedSpending()
    {
        // The bucket that named them is not counted, so it is not in the input.
        var bank = Account(100m);
        var cash = Account(30m, AccountPurpose.Spending);

        var split = Split([], [bank, cash]);

        split.Groups.ShouldBeEmpty();
        ShouldBePart(split.Rest, [], [bank], available: 0m, difference: 100m);
        split.UnlinkedSpending.ShouldBe([cash]);
        ShouldBeTotals(split, difference: 100m, unbudgeted: 30m);
    }

    [Fact]
    public void AnArchivedBucketCountedOnAPastDay_IsInItsGroup()
    {
        var bank = Account(100m);
        var closed = Savings(BucketGuid(1), 25m, [bank.AccountId], archived: true);
        var main = Savings(BucketGuid(2), 75m, [bank.AccountId]);

        var split = Split([main, closed], [bank]);

        var group = split.Groups.ShouldHaveSingleItem();
        ShouldBePart(group, [closed, main], [bank], available: 100m, difference: 0m);
        group.Buckets[0].Status.ShouldBe(BucketStatus.Archived);
    }

    [Fact]
    public void Unallocated_InAGroup_IsAMemberLikeAnyOther()
    {
        var bank = Account(100m);
        var spare = Unallocated(BucketGuid(1), 20m, [bank.AccountId]);
        var main = Savings(BucketGuid(2), 60m, [bank.AccountId]);

        var split = Split([main, spare], [bank]);

        var group = split.Groups.ShouldHaveSingleItem();
        ShouldBePart(group, [spare, main], [bank], available: 80m, difference: 20m);
        group.Buckets[0].SystemRole.ShouldBe(BucketSystemRole.Unallocated);
    }

    [Fact]
    public void APartWithAMissingBalance_HasNoDifference_AndTheRowHasNone()
    {
        var known = Account(100m, AccountPurpose.Spending);
        var unknown = Account(null);
        var other = Account(50m);
        var grouped = Savings(BucketGuid(1), 10m, [known.AccountId, unknown.AccountId]);
        var fine = Savings(BucketGuid(2), 40m, [other.AccountId]);
        var cash = Account(5m, AccountPurpose.Spending);

        var split = Split([grouped, fine], [known, unknown, other, cash]);

        // The surplus of a part that lacks a balance is not known either, so the row's unbudgeted money is partial.
        ShouldBePart(split.Groups[0], [grouped], [known, unknown], available: 10m, difference: null, reason: BudgetErrorCodes.ReconciliationBalanceMissing);
        ShouldBePart(split.Groups[1], [fine], [other], available: 40m, difference: 10m);
        ShouldBeTotals(split, difference: null, BudgetErrorCodes.ReconciliationBalanceMissing, unbudgeted: 5m);
    }

    [Fact]
    public void ARestWithAMissingBalance_HasThatReason()
    {
        var bank = Account(null);
        var main = Savings(BucketGuid(1), 10m, []);

        var split = Split([main], [bank]);

        ShouldBePart(split.Rest, [main], [bank], available: 10m, difference: null, reason: BudgetErrorCodes.ReconciliationBalanceMissing);
        ShouldBeTotals(split, difference: null, BudgetErrorCodes.ReconciliationBalanceMissing);
    }

    [Fact]
    public void AnUnlinkedSpendingAccountWithoutABalance_LeavesTheRowWithoutADifference_ButNotTheOtherParts()
    {
        var bank = Account(100m);
        var cash = Account(null, AccountPurpose.Spending);
        var wallet = Account(8m, AccountPurpose.Spending);
        var main = Savings(BucketGuid(1), 90m, [bank.AccountId]);

        var split = Split([main], [bank, cash, wallet]);

        ShouldBePart(split.Groups.ShouldHaveSingleItem(), [main], [bank], available: 90m, difference: 10m);
        ShouldBeEmptyRest(split);
        split.UnlinkedSpending.ShouldBe([cash, wallet]);
        ShouldBeTotals(split, difference: null, BudgetErrorCodes.ReconciliationBalanceMissing, unbudgeted: 8m);
    }

    [Fact]
    public void ARestWithMoneyAndNoSavingsAccount_HasNoAccounts_EvenBesideUnlinkedSpendingAccounts()
    {
        var cash = Account(80m, AccountPurpose.Spending);
        var empty = Savings(BucketGuid(1), 0m, []);
        var main = Savings(BucketGuid(2), 5m, []);

        var split = Split([empty, main], [cash]);

        ShouldBePart(split.Rest, [empty, main], [], available: 5m, difference: null, reason: BudgetErrorCodes.ReconciliationNoAccounts);
        ShouldBeTotals(split, difference: null, BudgetErrorCodes.ReconciliationNoAccounts, unbudgeted: 80m);
    }

    [Fact]
    public void ARestOfEmptyBucketsWithoutAnAccount_IsSettled_BesideAGroup()
    {
        var bank = Account(100m);
        var main = Savings(BucketGuid(1), 70m, [bank.AccountId]);
        var empty = Unallocated(BucketGuid(2), 0m, []);

        var split = Split([main, empty], [bank]);

        ShouldBePart(split.Groups.ShouldHaveSingleItem(), [main], [bank], available: 70m, difference: 30m);
        ShouldBePart(split.Rest, [empty], [], available: 0m, difference: 0m);
        ShouldBeTotals(split, difference: 30m);
    }

    [Fact]
    public void ARestOfEmptyBucketsWithoutAnAccount_IsSettled_BesideAnUnlinkedSpendingAccount()
    {
        var cash = Account(80m, AccountPurpose.Spending);
        var empty = Savings(BucketGuid(1), 0m, []);

        var split = Split([empty], [cash]);

        ShouldBePart(split.Rest, [empty], [], available: 0m, difference: 0m);
        ShouldBeTotals(split, difference: 0m, unbudgeted: 80m);
    }

    [Fact]
    public void ARestOfEmptyBuckets_IsSettled_AlsoWhenAnUnlinkedSpendingAccountHasNoBalance()
    {
        var cash = Account(null, AccountPurpose.Spending);
        var empty = Savings(BucketGuid(1), 0m, []);

        var split = Split([empty], [cash]);

        ShouldBePart(split.Rest, [empty], [], available: 0m, difference: 0m);
        ShouldBeTotals(split, difference: null, BudgetErrorCodes.ReconciliationBalanceMissing);
    }

    [Fact]
    public void EmptyBucketsInACurrencyWithoutAnyAccount_HaveNoAccounts()
    {
        var empty = Savings(BucketGuid(1), 0m, []);

        var split = Split([empty], []);

        ShouldBePart(split.Rest, [empty], [], available: 0m, difference: null, reason: BudgetErrorCodes.ReconciliationNoAccounts);
        ShouldBeTotals(split, difference: null, BudgetErrorCodes.ReconciliationNoAccounts);
    }

    [Fact]
    public void AMissingBalance_IsTheRowsReason_BeforeNoAccounts()
    {
        var cash = Account(null, AccountPurpose.Spending);
        var main = Savings(BucketGuid(1), 10m, []);

        var split = Split([main], [cash]);

        split.Rest.Reason.ShouldBe(BudgetErrorCodes.ReconciliationNoAccounts);
        ShouldBeTotals(split, difference: null, BudgetErrorCodes.ReconciliationBalanceMissing);
    }

    [Fact]
    public void OnlyUnlinkedSpendingAccounts_GiveNoDifference_AndAreAllUnbudgeted()
    {
        var cash = Account(80m, AccountPurpose.Spending);
        var wallet = Account(20m, AccountPurpose.Spending);

        var split = Split([], [cash, wallet]);

        split.Groups.ShouldBeEmpty();
        ShouldBeEmptyRest(split);
        ShouldBeTotals(split, difference: 0m, unbudgeted: 100m);
    }

    [Fact]
    public void TwoPartsThatCancelOut_KeepTheirOwnDifferences_AndTheRowIsZero()
    {
        var x = Account(110m);
        var bank = Account(40m);
        var grouped = Savings(BucketGuid(1), 100m, [x.AccountId]);
        var loose = Savings(BucketGuid(2), 50m, []);

        var split = Split([grouped, loose], [x, bank]);

        ShouldBePart(split.Groups.ShouldHaveSingleItem(), [grouped], [x], available: 100m, difference: 10m);
        ShouldBePart(split.Rest, [loose], [bank], available: 50m, difference: -10m);
        ShouldBeTotals(split, difference: 0m);
    }

    [Fact]
    public void Groups_AreOrderedByTheirOldestBucket()
    {
        var x = Account(1m);
        var y = Account(2m);
        var z = Account(3m);
        var first = Savings(BucketGuid(1), 0m, [z.AccountId]);
        var second = Savings(BucketGuid(2), 0m, [y.AccountId]);
        var third = Savings(BucketGuid(3), 0m, [x.AccountId]);
        var fourth = Savings(BucketGuid(4), 0m, [z.AccountId]);

        var split = Split([fourth, third, second, first], [x, y, z]);

        split.Groups.Select(group => group.Buckets[0].Id).ShouldBe([first.Bucket.Id, second.Bucket.Id, third.Bucket.Id]);
        split.Groups[0].Buckets.Select(bucket => bucket.Id).ShouldBe([first.Bucket.Id, fourth.Bucket.Id]);
    }

    private static ReconciliationSplit Split(CountedBucket[] buckets, AccountBalanceOnDto[] accounts) =>
        ReconciliationParts.Split(Currency.Pln, buckets, accounts);

    private static void ShouldBePart(
        ReconciliationPart part,
        CountedBucket[] buckets,
        AccountBalanceOnDto[] accounts,
        decimal available,
        decimal? difference,
        decimal unbudgeted = 0m,
        string? reason = null)
    {
        part.Buckets.ShouldBe(buckets.Select(bucket => bucket.Bucket));
        part.Accounts.ShouldBe(accounts);
        part.BucketsAvailable.ShouldBe(Pln(available));
        part.Difference.ShouldBe(difference is { } amount ? Pln(amount) : null);
        part.Unbudgeted.ShouldBe(Pln(unbudgeted));
        part.Reason.ShouldBe(reason);
    }

    private static void ShouldBeEmptyRest(ReconciliationSplit split) => ShouldBePart(split.Rest, [], [], available: 0m, difference: 0m);

    private static void ShouldBeTotals(ReconciliationSplit split, decimal? difference, string? reason = null, decimal unbudgeted = 0m)
    {
        split.Difference.ShouldBe(difference is { } amount ? Pln(amount) : null);
        split.Reason.ShouldBe(reason);
        split.Unbudgeted.ShouldBe(Pln(unbudgeted));
    }
}
