using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace FinTrack.E2E.Tests.Behaviour;

/// <summary>
/// Prepares and reads a test's data through the Api, without the browser. Every test of a class shares one owner, so every bucket has a
/// name of its own and a test asserts only on what it made.
/// </summary>
/// <param name="api">The client on <c>/api/v1/</c>.</param>
/// <param name="today">The day the test started, in the owner's time zone.</param>
internal sealed class Seed(HttpClient api, DateOnly today)
{
    /// <summary>
    /// The owner of every test: Polish formats, Warsaw, PLN. Saving what is stored already changes nothing, and it puts back what a test
    /// that changed the settings left.
    /// </summary>
    public async Task SettingsAsync()
    {
        using var response = await api.PutAsJsonAsync(
            "settings",
            new { reportingCurrency = "PLN", timeZone = "Europe/Warsaw", locale = "pl-PL" },
            TestContext.Current.CancellationToken);
        await ExpectSuccessAsync(response);
    }

    /// <summary>Creates a savings bucket whose name starts with <paramref name="prefix"/> and is like no other.</summary>
    public async Task<SeededBucket> BucketAsync(string prefix, string currency = "PLN", bool exact = false)
    {
        var bucket = new SeededBucket(Guid.CreateVersion7(), exact ? prefix : UniqueName(prefix), currency);
        await PostAsync("buckets", new { id = bucket.Id, name = bucket.Name, currency, kind = "Savings" });
        return bucket;
    }

    /// <summary>Gives the bucket its opening balance, dated today.</summary>
    public Task OpeningBalanceAsync(SeededBucket bucket, decimal amount) => PostAsync("journal/opening-balances", new
    {
        id = Guid.CreateVersion7(),
        amount = Amount(bucket, amount),
        occurredOn = Day(today),
        bucketId = bucket.Id,
    });

    /// <summary>Puts money into the bucket on <paramref name="day"/>.</summary>
    public Task DepositAsync(SeededBucket bucket, decimal amount, DateOnly day) => PostAsync("journal/deposits", new
    {
        id = Guid.CreateVersion7(),
        amount = Amount(bucket, amount),
        occurredOn = Day(day),
        bucketId = bucket.Id,
    });

    /// <summary>Borrows from the bucket, dated today, with the money leaving the app.</summary>
    public Task BorrowAsync(SeededBucket lender, decimal principal) => PostAsync("journal/borrows", new
    {
        id = Guid.CreateVersion7(),
        lenderBucketId = lender.Id,
        principal = Amount(lender, principal),
        occurredOn = Day(today),
    });

    /// <summary>Records a limit of the bucket, dated today: an entry that moves no money.</summary>
    public Task LimitAsync(SeededBucket bucket, decimal limit) =>
        PostAsync($"buckets/{bucket.Id}/limit", new { id = Guid.CreateVersion7(), occurredOn = Day(today), limit = Amount(bucket, limit) });

    /// <summary>Creates a monthly plan of the bucket from this month, dated today: an entry that moves no money.</summary>
    public async Task<Guid> PlanAsync(SeededBucket bucket, decimal amount)
    {
        var id = Guid.CreateVersion7();
        await PostAsync("plans", new { id, bucketId = bucket.Id, amount = Amount(bucket, amount), validFrom = Month(today), occurredOn = Day(today) });
        return id;
    }

    /// <summary>Pauses the plan from this month, until changed.</summary>
    public Task PauseAsync(Guid planId) =>
        PostAsync($"plans/{planId}/pauses", new { id = Guid.CreateVersion7(), from = Month(today), mode = "Shift", occurredOn = Day(today) });

    /// <summary>Creates a PLN bank account.</summary>
    public async Task<Guid> AccountAsync(string name)
    {
        var id = Guid.CreateVersion7();
        await PostAsync("accounts", new { id, name, currency = "PLN", kind = "Bank" });
        return id;
    }

    /// <summary>Archives an account that holds nothing.</summary>
    public Task ArchiveAccountAsync(Guid accountId) => PostAsync($"accounts/{accountId}/archive", new { });

    /// <summary>Sets the bucket's priority for the allocation preview, or takes it away with <c>null</c>.</summary>
    public Task PriorityAsync(SeededBucket bucket, int? priority) => PostAsync($"buckets/{bucket.Id}/priority", new { priority });

    /// <summary>The bucket's journal entries, newest first.</summary>
    public async Task<IReadOnlyList<SeededEntry>> JournalAsync(SeededBucket bucket)
    {
        using var response = await api.GetAsync($"journal?bucketId={bucket.Id}&limit=200", TestContext.Current.CancellationToken);
        await ExpectSuccessAsync(response);
        var page = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return
        [
            .. page.GetProperty("entries").EnumerateArray().Select(entry => new SeededEntry(
                entry.GetProperty("id").GetGuid(),
                entry.GetProperty("type").GetString()!,
                decimal.Parse(entry.GetProperty("amount").GetProperty("amount").GetString()!, CultureInfo.InvariantCulture))),
        ];
    }

    /// <summary>A name no other test uses.</summary>
    public static string UniqueName(string prefix) => $"{prefix} {Guid.NewGuid().ToString("N")[..8]}";

    private static object Amount(SeededBucket bucket, decimal amount) =>
        new { amount = amount.ToString("0.00", CultureInfo.InvariantCulture), currency = bucket.Currency };

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Month(DateOnly day) => day.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private async Task PostAsync(string path, object body)
    {
        using var response = await api.PostAsJsonAsync(path, body, TestContext.Current.CancellationToken);
        await ExpectSuccessAsync(response);
    }

    private static async Task ExpectSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            throw new InvalidOperationException($"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri} answered {(int)response.StatusCode}: {body}");
        }
    }
}

/// <summary>A bucket a test made.</summary>
internal sealed record SeededBucket(Guid Id, string Name, string Currency)
{
    /// <summary>How a list of targets names it.</summary>
    public string Option => $"{Name} · {Currency}";
}

/// <summary>An entry of the journal, as far as the tests look at it.</summary>
internal sealed record SeededEntry(Guid Id, string Type, decimal Amount);
