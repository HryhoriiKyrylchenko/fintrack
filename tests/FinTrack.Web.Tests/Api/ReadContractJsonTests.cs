using System.Text.Json;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Settings;
using FinTrack.Shared.Kernel.Json;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Web.Tests.Api;

/// <summary>
/// The Web app reads the overview and journal exactly as the Api writes them (the same JSON as the Api's
/// pinned shapes), with the shared strict options: amounts keep their scale, nulls stay null.
/// </summary>
public class ReadContractJsonTests
{
    [Fact]
    public void Overview_IsRead()
    {
        const string Json =
            "{\"reportingCurrency\":\"PLN\",\"asOf\":\"2026-01-15\",\"totals\":["
            + "{\"currency\":\"PLN\",\"available\":{\"amount\":\"10.50\",\"currency\":\"PLN\"},\"conversion\":null},"
            + "{\"currency\":\"EUR\",\"available\":{\"amount\":\"2.00\",\"currency\":\"EUR\"},\"conversion\":{\"amount\":{\"amount\":\"8.55\",\"currency\":\"PLN\"},\"rate\":\"4.2735\",\"rateDate\":\"2026-01-14\"}}],"
            + "\"reportingTotal\":{\"amount\":null,\"rateDate\":null,\"unavailableReason\":\"fx.rate_unavailable\"},"
            + "\"buckets\":[{\"id\":\"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b\",\"name\":null,\"currency\":\"PLN\",\"kind\":\"Savings\",\"profile\":null,\"systemRole\":\"Unallocated\","
            + "\"available\":{\"amount\":\"10.50\",\"currency\":\"PLN\"},\"netContributed\":{\"amount\":\"10.50\",\"currency\":\"PLN\"},\"outstandingPrincipal\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"dueByPlans\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"shortfall\":{\"amount\":\"0.00\",\"currency\":\"PLN\"}}]}";

        var overview = JsonSerializer.Deserialize<BudgetOverviewDto>(Json, FinTrackJson.Options)!;

        overview.AsOf.ShouldBe(new DateOnly(2026, 1, 15));
        overview.Totals[1].Conversion.ShouldBe(new ConversionDto(Money.From(8.55m, Currency.Pln), 4.2735m, new DateOnly(2026, 1, 14)));
        overview.Totals[0].Available.Amount.Scale.ShouldBe((byte)2);
        overview.ReportingTotal.ShouldBe(new ReportingTotalDto(null, null, "fx.rate_unavailable"));
        overview.Buckets.ShouldHaveSingleItem().OutstandingPrincipal.Amount.Scale.ShouldBe((byte)2);
        overview.Buckets[0].DueByPlans.Amount.Scale.ShouldBe((byte)2);
        overview.Buckets[0].Limit.ShouldBeNull();
        overview.Buckets[0].LimitReached.ShouldBeFalse();
        overview.Attention.ShouldBeEmpty();
    }

    [Fact]
    public void AnOverviewWithoutTheDueFigures_IsRefused_AsReadingIsStrict()
    {
        const string Json =
            "{\"reportingCurrency\":\"PLN\",\"asOf\":\"2026-01-15\",\"totals\":[],"
            + "\"reportingTotal\":{\"amount\":null,\"rateDate\":null,\"unavailableReason\":\"fx.rate_unavailable\"},"
            + "\"buckets\":[{\"id\":\"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b\",\"name\":null,\"currency\":\"PLN\",\"kind\":\"Savings\",\"profile\":null,\"systemRole\":\"Unallocated\","
            + "\"available\":{\"amount\":\"10.50\",\"currency\":\"PLN\"},\"netContributed\":{\"amount\":\"10.50\",\"currency\":\"PLN\"},\"outstandingPrincipal\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},"
            + "\"shortfall\":{\"amount\":\"0.00\",\"currency\":\"PLN\"}}]}";

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<BudgetOverviewDto>(Json, FinTrackJson.Options));
    }

    [Fact]
    public void JournalPage_IsRead()
    {
        const string Json =
            "{\"entries\":[{\"id\":\"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b\",\"type\":\"Transfer\",\"occurredOn\":\"2026-01-14\",\"recordedAt\":\"2026-01-15T09:30:00.123Z\",\"note\":null,\"tags\":[\"move\"],"
            + "\"groupId\":null,\"source\":\"Manual\",\"externalId\":null,\"bucketId\":null,\"amount\":null,"
            + "\"fromBucketId\":\"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2d\",\"toBucketId\":\"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2e\","
            + "\"fromAmount\":{\"amount\":\"43.50\",\"currency\":\"PLN\"},\"toAmount\":{\"amount\":\"10.00\",\"currency\":\"EUR\"},\"fee\":{\"amount\":\"0.50\",\"currency\":\"PLN\"},"
            + "\"rate\":\"0.232558139535\",\"reversedEntryId\":null,\"reversedBy\":\"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2c\"}],\"nextCursor\":null}";

        var page = JsonSerializer.Deserialize<JournalPageDto>(Json, FinTrackJson.Options)!;

        var entry = page.Entries.ShouldHaveSingleItem();
        entry.Type.ShouldBe(JournalEntryType.Transfer);
        entry.RecordedAt.ShouldBe(new DateTimeOffset(2026, 1, 15, 9, 30, 0, 123, TimeSpan.Zero));
        entry.Tags.ShouldBe(["move"]);
        entry.Fee.ShouldBe(Money.From(0.50m, Currency.Pln));
        entry.Rate.ShouldBe(0.232558139535m);
        entry.ReversedBy.ShouldBe(Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2c"));
        page.NextCursor.ShouldBeNull();
    }

    [Fact]
    public void JournalPage_WithAnUnknownProperty_IsRejected()
    {
        const string Json = """{"entries":[],"nextCursor":null,"extra":1}""";

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<JournalPageDto>(Json, FinTrackJson.Options));
    }

    [Fact]
    public void Bucket_IsRead_WithAndWithoutItsHomeAccounts()
    {
        const string Old = """{"id":"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b","name":"Cushion","currency":"PLN","kind":"Savings","profile":null,"status":"Active","systemRole":"None"}""";
        const string New = """{"id":"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b","name":"Cushion","currency":"PLN","kind":"Savings","profile":null,"status":"Active","systemRole":"None","homeAccountIds":["0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2c"]}""";

        JsonSerializer.Deserialize<BucketDto>(Old, FinTrackJson.Options)!.HomeAccountIds.ShouldBeEmpty();
        JsonSerializer.Deserialize<BucketDto>(New, FinTrackJson.Options)!.HomeAccountIds.ShouldBe([Guid.Parse("0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2c")]);
    }

    [Fact]
    public void Bucket_IsRead_WithAGoal_WithANullOne_AndWithoutTheProperty()
    {
        const string Old = """{"id":"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b","name":"Cushion","currency":"PLN","kind":"Savings","profile":null,"status":"Active","systemRole":"None","homeAccountIds":[]}""";
        var none = Old[..^1] + ",\"goal\":null}";
        var set = Old[..^1] + ""","goal":{"targetMonth":"2026-12","requiredMonthly":{"amount":"41.67","currency":"PLN"},"forecastMonth":"2027-02"}}""";
        var unknown = Old[..^1] + ""","goal":{"targetMonth":"2025-12","requiredMonthly":null,"forecastMonth":null}}""";

        JsonSerializer.Deserialize<BucketDto>(Old, FinTrackJson.Options)!.Goal.ShouldBeNull();
        JsonSerializer.Deserialize<BucketDto>(none, FinTrackJson.Options)!.Goal.ShouldBeNull();
        var goal = JsonSerializer.Deserialize<BucketDto>(set, FinTrackJson.Options)!.Goal;
        goal.ShouldBe(new GoalDto(new YearMonth(2026, 12), Money.From(41.67m, Currency.Pln), new YearMonth(2027, 2)));
        goal!.RequiredMonthly!.Amount.Scale.ShouldBe((byte)2);
        JsonSerializer.Deserialize<BucketDto>(unknown, FinTrackJson.Options)!.Goal.ShouldBe(new GoalDto(new YearMonth(2025, 12)));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(",\"goal\":null", false)]
    [InlineData(",\"goal\":{\"targetMonth\":\"2026-12\",\"requiredMonthly\":{\"amount\":\"41.67\",\"currency\":\"PLN\"},\"forecastMonth\":null}", true)]
    public void OverviewBucket_IsRead_WithAndWithoutAGoal(string goal, bool set)
    {
        var json =
            "{\"reportingCurrency\":\"PLN\",\"asOf\":\"2026-01-15\",\"totals\":[],"
            + "\"reportingTotal\":{\"amount\":null,\"rateDate\":null,\"unavailableReason\":\"fx.rate_unavailable\"},"
            + "\"buckets\":[{\"id\":\"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b\",\"name\":\"Holiday\",\"currency\":\"PLN\",\"kind\":\"Savings\",\"profile\":null,\"systemRole\":\"None\","
            + "\"available\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"netContributed\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"outstandingPrincipal\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},"
            + "\"dueByPlans\":{\"amount\":\"0.00\",\"currency\":\"PLN\"},\"shortfall\":{\"amount\":\"0.00\",\"currency\":\"PLN\"}" + goal + "}]}";

        var read = JsonSerializer.Deserialize<BudgetOverviewDto>(json, FinTrackJson.Options)!.Buckets.ShouldHaveSingleItem().Goal;

        read.ShouldBe(set ? new GoalDto(new YearMonth(2026, 12), Money.From(41.67m, Currency.Pln)) : null);
    }

    [Fact]
    public void Bucket_IsRead_WithAPriority_WithANullOne_AndWithoutTheProperty()
    {
        const string Old = """{"id":"0190a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b","name":"Cushion","currency":"PLN","kind":"Savings","profile":null,"status":"Active","systemRole":"None","homeAccountIds":[],"goal":null}""";

        JsonSerializer.Deserialize<BucketDto>(Old, FinTrackJson.Options)!.Priority.ShouldBeNull();
        JsonSerializer.Deserialize<BucketDto>(Old[..^1] + ",\"priority\":null}", FinTrackJson.Options)!.Priority.ShouldBeNull();
        JsonSerializer.Deserialize<BucketDto>(Old[..^1] + ",\"priority\":2}", FinTrackJson.Options)!.Priority.ShouldBe(2);
    }

    [Fact]
    public void Settings_AreRead_WithAndWithoutTheRemainderPolicy()
    {
        const string Old = """{"reportingCurrency":"PLN","timeZone":"Europe/Warsaw","locale":"pl-PL"}""";

        JsonSerializer.Deserialize<OwnerSettingsDto>(Old, FinTrackJson.Options)!.RemainderPolicy.ShouldBe(RemainderPolicy.Ask);
        JsonSerializer.Deserialize<OwnerSettingsDto>(Old[..^1] + ",\"remainderPolicy\":\"RepayLoan\"}", FinTrackJson.Options)!
            .RemainderPolicy.ShouldBe(RemainderPolicy.RepayLoan);
    }
}
