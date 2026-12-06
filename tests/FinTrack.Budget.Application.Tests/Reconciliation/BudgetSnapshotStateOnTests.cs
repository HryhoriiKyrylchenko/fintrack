using FinTrack.Budget.Domain.Buckets;

namespace FinTrack.Budget.Application.Tests.Reconciliation;

/// <summary>
/// <c>BudgetSnapshot.StateOn</c> (plan 2 step 4): the state on a day, as known today. Entries dated after the day are left out; a reversal
/// counts whatever its own date.
/// </summary>
public class BudgetSnapshotStateOnTests
{
    private readonly ReadScenario scenario = new();

    [Fact]
    public async Task AnEntryDatedAfterTheDay_IsLeftOut_AndOneOnTheDayIsCounted()
    {
        var bucket = scenario.Savings("Cushion");
        scenario.Opening(bucket, 100m, daysAgo: 30);
        scenario.Deposit(bucket, 50m, daysAgo: 10);
        scenario.Deposit(bucket, 7m, daysAgo: 9);

        var snapshot = await Load();

        Available(snapshot, bucket, daysAgo: 10).ShouldBe(150m);
        Available(snapshot, bucket, daysAgo: 11).ShouldBe(100m);
        Available(snapshot, bucket, daysAgo: 0).ShouldBe(157m);
    }

    [Fact]
    public async Task AReversalDatedAfterTheDay_OfAnEarlierEntry_Applies_SoTheEntryNeverHappened()
    {
        var bucket = scenario.Savings("Cushion");
        scenario.Opening(bucket, 100m, daysAgo: 30);
        var deposit = scenario.Deposit(bucket, 50m, daysAgo: 20);
        scenario.Reverse(deposit, daysAgo: 2);

        var snapshot = await Load();

        Available(snapshot, bucket, daysAgo: 10).ShouldBe(100m);
        Available(snapshot, bucket, daysAgo: 20).ShouldBe(100m);
    }

    [Fact]
    public async Task AReversalOfAnEntryDatedAfterTheDay_DoesNotBreakTheReplay()
    {
        var bucket = scenario.Savings("Cushion");
        scenario.Opening(bucket, 100m, daysAgo: 30);
        var deposit = scenario.Deposit(bucket, 50m, daysAgo: 5);
        scenario.Reverse(deposit, daysAgo: 4);

        Available(await Load(), bucket, daysAgo: 10).ShouldBe(100m);
    }

    [Fact]
    public async Task TheStateIsForTheDayGiven()
    {
        var snapshot = await Load();

        snapshot.StateOn(new DateOnly(2025, 12, 1)).Today.ShouldBe(new DateOnly(2025, 12, 1));
    }

    private static decimal Available(BudgetSnapshot snapshot, Bucket bucket, int daysAgo) =>
        snapshot.StateOn(ReadScenario.Today.AddDays(-daysAgo)).BalanceOf(bucket.BucketId).Available.Amount;

    private async Task<BudgetSnapshot> Load() => (await scenario.Loader.LoadAsync(TestContext.Current.CancellationToken)).Value;
}
