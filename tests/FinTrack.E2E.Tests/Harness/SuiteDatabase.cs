using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.E2E.Tests.Harness;

/// <summary>
/// The throwaway database of one run. The name is generated here and nowhere else: no setting, parameter or environment
/// variable can choose another one, because the same server holds the developer's real database.
/// </summary>
internal sealed partial class SuiteDatabase
{
    private const string AddressVariable = "FINTRACK_TEST_MONGO";
    private const string DefaultAddress = "mongodb://localhost:27017/?replicaSet=rs0";

    private readonly IMongoClient client;

    private SuiteDatabase(string address, string name)
    {
        Address = address;
        Name = name;
        client = new MongoClient(address);
    }

    /// <summary>The server's address, checked to be on this machine.</summary>
    public string Address { get; }

    /// <summary>The generated name.</summary>
    public string Name { get; }

    /// <summary>Generates a name on the server of <c>FINTRACK_TEST_MONGO</c>, and refuses it when the database is there already.</summary>
    public static async Task<SuiteDatabase> CreateAsync(TimeProvider time, CancellationToken cancellationToken)
    {
        var address = Environment.GetEnvironmentVariable(AddressVariable);
        var database = new SuiteDatabase(
            VerifiedAddress(string.IsNullOrWhiteSpace(address) ? DefaultAddress : address),
            VerifiedName(NewName(time)));
        if (await database.HasCollectionsAsync(cancellationToken))
        {
            throw new InvalidOperationException($"The database {database.Name} exists already; nothing was done with it.");
        }

        return database;
    }

    /// <summary><c>fintrack_e2e_suite_&lt;UTC time&gt;_&lt;random&gt;</c>.</summary>
    public static string NewName(TimeProvider time) => string.Create(
        CultureInfo.InvariantCulture,
        $"fintrack_e2e_suite_{time.GetUtcNow():yyyyMMddHHmmss}_{RandomNumberGenerator.GetHexString(8, lowercase: true)}");

    /// <summary>The one check of a name, before the Api starts on it and again before the drop: returns the name or throws.</summary>
    public static string VerifiedName(string name) => ThrowawayName().IsMatch(name)
        ? name
        : throw new InvalidOperationException($"'{name}' is not the name of an end-to-end database (fintrack_e2e_*); nothing was done with it.");

    /// <summary>Returns the address when every host in it is this machine, otherwise throws. The message never repeats the address: it may hold a password.</summary>
    public static string VerifiedAddress(string address)
    {
        var match = PlainAddress().Match(address);
        if (!match.Success || ProxyOption().IsMatch(address))
        {
            throw new InvalidOperationException($"The MongoDB address ({AddressVariable}) is not a plain mongodb:// address of this machine.");
        }

        if (!match.Groups["hosts"].Value.Split(',').All(host => LoopbackHost().IsMatch(host)))
        {
            throw new InvalidOperationException($"The MongoDB address ({AddressVariable}) names a host that is not this machine.");
        }

        return address;
    }

    /// <summary>Whether the database has collections. It looks at this database only and never lists the others.</summary>
    public async Task<bool> HasCollectionsAsync(CancellationToken cancellationToken)
    {
        using var names = await client.GetDatabase(VerifiedName(Name)).ListCollectionNamesAsync(cancellationToken: cancellationToken);
        return await names.AnyAsync(cancellationToken);
    }

    /// <summary>
    /// Drops the database. The Api must have stopped: it would make the database again. The second look catches a process of
    /// the Api that was still ending.
    /// </summary>
    public async Task DropAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.DropDatabaseAsync(VerifiedName(Name), cancellationToken);
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
            if (!await HasCollectionsAsync(cancellationToken))
            {
                return;
            }
        }

        throw new InvalidOperationException($"The database {Name} is still there after the drop: something still writes to it.");
    }

    /// <summary>
    /// Deletes the stored reference rates dated <paramref name="first"/> through <paramref name="last"/>, and nothing else: only the
    /// rate collection, never owner data. The Api must have stopped. Returns how many sets were deleted.
    /// </summary>
    public async Task<long> DeleteStoredRatesAsync(DateOnly first, DateOnly last, CancellationToken cancellationToken)
    {
        // The stored date is the text yyyy-MM-dd, which sorts in date order.
        var dates = Builders<BsonDocument>.Filter.Gte("date", first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            & Builders<BsonDocument>.Filter.Lte("date", last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var rates = client.GetDatabase(VerifiedName(Name)).GetCollection<BsonDocument>("ref_fx_rates");
        return (await rates.DeleteManyAsync(dates, cancellationToken)).DeletedCount;
    }

    /// <summary>Makes one collection, so that a test of the drop has something to drop.</summary>
    internal Task WriteSomethingAsync(CancellationToken cancellationToken) =>
        client.GetDatabase(VerifiedName(Name)).GetCollection<BsonDocument>("probe").InsertOneAsync([], cancellationToken: cancellationToken);

    // \z and not $: nothing may follow, not even a line break.
    [GeneratedRegex(@"^fintrack_e2e_[a-z0-9_]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex ThrowawayName();

    [GeneratedRegex(@"^mongodb://(?:[^/?#@]*@)?(?<hosts>[^/?#@]+)(?:[/?]|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex PlainAddress();

    [GeneratedRegex("[?&;]proxyHost=", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ProxyOption();

    [GeneratedRegex(@"^(?:localhost|127\.\d{1,3}\.\d{1,3}\.\d{1,3}|\[::1\])(?::\d{1,5})?\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex LoopbackHost();
}
