using FinTrack.Web.Reconcile;
using static FinTrack.Web.Tests.Accounts.AccountTestSupport;

namespace FinTrack.Web.Tests.Reconcile;

/// <summary>The reconciliation call always names its day (plan 2 step 5) and reads the Api's rows.</summary>
public class ReconciliationClientTests
{
    private readonly List<(HttpMethod Method, string Uri, string? Body)> sent = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_AsksForTheDayExplicitly_WhateverTheCulture()
    {
        var client = new ReconciliationClient(RecordingApi(sent, "[]"));

        var result = await client.GetAsync(new DateOnly(2026, 11, 5), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        sent.ShouldHaveSingleItem().ShouldBe((HttpMethod.Get, Base + "v1/reconciliation?asOf=2026-11-05", null));
    }

    [Fact]
    public async Task Get_ReadsARowWithItsAccountsAndProposal()
    {
        const string Answer = "[{\"currency\":\"PLN\",\"bucketsAvailable\":{\"amount\":\"900.00\",\"currency\":\"PLN\"},"
            + "\"accounts\":[{\"accountId\":\"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b\",\"balance\":{\"amount\":\"1000.00\",\"currency\":\"PLN\"},\"observedOn\":\"2026-11-20\"}],"
            + "\"difference\":{\"amount\":\"100.00\",\"currency\":\"PLN\"},\"reason\":null,\"mixedDates\":false,"
            + "\"proposedAdjustment\":{\"unallocated\":\"PLN\",\"amount\":{\"amount\":\"100.00\",\"currency\":\"PLN\"},\"direction\":\"Increase\"},"
            + "\"unbudgeted\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"groups\":[],"
            + "\"rest\":{\"bucketIds\":[],\"accounts\":[],\"bucketsAvailable\":{\"amount\":\"900.00\",\"currency\":\"PLN\"},"
            + "\"difference\":{\"amount\":\"100.00\",\"currency\":\"PLN\"},\"reason\":null}}]";
        var client = new ReconciliationClient(RecordingApi(sent, Answer));

        var row = (await client.GetAsync(new DateOnly(2026, 11, 29), Cancellation)).Value!.ShouldHaveSingleItem();

        row.Currency.Code.ShouldBe("PLN");
        row.Accounts.ShouldHaveSingleItem().ObservedOn.ShouldBe(new DateOnly(2026, 11, 20));
        row.Difference!.Amount.ShouldBe(100m);
        row.ProposedAdjustment!.Unallocated!.Code.ShouldBe("PLN");
    }
}
