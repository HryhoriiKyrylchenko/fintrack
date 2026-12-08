using FinTrack.Shared.Infrastructure.Fx;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Kernel.Monetary;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Api.IntegrationTests.Fx;

/// <summary>
/// The Api registers the FX rate provider (plan 1a D8) with its stored rates and recorded ranges (plan 2 C5);
/// its options default to Frankfurter with a 5 s limit.
/// </summary>
public sealed class FxRateCompositionTests(ApiFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheProvider_IsFrankfurter_WithTheDefaults()
    {
        await using var scope = fixture.Services.CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<IFxRateProvider>().ShouldBeOfType<FrankfurterFxRateProvider>();
        var options = fixture.Services.GetRequiredService<IOptions<FxRateOptions>>().Value;
        options.BaseAddress.ShouldBe(new Uri("https://api.frankfurter.dev/v1/"));
        options.Timeout.ShouldBe(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task TheRatesAndTheRecordedRanges_HaveTheirCollectionsAndIndexes()
    {
        fixture.Services.GetRequiredService<ReferenceCollection<FxRateSet>>().ShouldNotBeNull();
        fixture.Services.GetRequiredService<ReferenceCollection<FxRateRange>>().ShouldNotBeNull();

        await fixture.Services.GetRequiredService<MongoIndexRunner>().EnsureCreatedAsync(Cancellation);

        var database = fixture.Services.GetRequiredService<IMongoDatabase>();
        (await IndexNamesAsync(database, FxRateSet.CollectionName)).ShouldContain("base_date_unique");
        (await IndexNamesAsync(database, FxRateRange.CollectionName)).ShouldContain("base_from");
    }

    [Theory]
    [InlineData("FxRates:Timeout", "00:00:06")]
    [InlineData("FxRates:Timeout", "00:00:00")]
    [InlineData("FxRates:BaseAddress", "https://api.frankfurter.dev/v1")]
    public async Task InvalidOptions_FailAtStart(string key, string value)
    {
        await using var services = ApiFixture.BuildServices(fixture.ConnectionString, fixture.DatabaseName, more: new Dictionary<string, string?> { [key] = value });

        Should.Throw<OptionsValidationException>(() => services.GetRequiredService<IOptions<FxRateOptions>>().Value);
    }

    private static async Task<List<string>> IndexNamesAsync(IMongoDatabase database, string collectionName) =>
        (await database.GetCollection<BsonDocument>(collectionName).Indexes.List(Cancellation).ToListAsync(Cancellation))
            .Select(index => index["name"].AsString)
            .ToList();
}
