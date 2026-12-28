namespace FinTrack.E2E.Tests.Harness;

/// <summary>Where the Api gets its rates from.</summary>
public enum RateSource
{
    /// <summary>The suite's stub with the invented rates of <see cref="SuiteRates"/>.</summary>
    Stub,

    /// <summary>An address where nothing answers, as if there were no network.</summary>
    Offline,
}

/// <summary>The environment of the Api's process: every setting is given explicitly, and nothing of the caller's settings is left.</summary>
internal static class ApiEnvironment
{
    // Settings the Api or Core Tools would read. On Linux the names of environment variables are case-sensitive but .NET's
    // configuration is not, so an inherited MONGO__DATABASENAME would compete with ours.
    private static readonly string[] ReadByTheApi =
    [
        "Mongo", "FinTrack", "FxRates", "OutboxSweepSchedule", "ConnectionStrings", "AzureWebJobs", "AzureFunctions", "AZURE_FUNCTIONS_",
        "FUNCTIONS_", "ASPNETCORE_", "DOTNET_ENVIRONMENT", "Values__", "Host__",
    ];

    /// <summary>Removes every inherited setting from <paramref name="environment"/> and writes the suite's.</summary>
    public static void Apply(IDictionary<string, string?> environment, SuiteDatabase database, Guid ownerId, Uri rates, RateSource source) =>
        Apply(environment, database.Address, database.Name, ownerId, rates, source);

    internal static void Apply(IDictionary<string, string?> environment, string address, string name, Guid ownerId, Uri rates, RateSource source)
    {
        foreach (var inherited in environment.Keys.Where(key => ReadByTheApi.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            environment.Remove(inherited);
        }

        var database = SuiteDatabase.VerifiedName(name);
        environment["AzureWebJobsStorage"] = "UseDevelopmentStorage=true";
        environment["FUNCTIONS_WORKER_RUNTIME"] = "dotnet-isolated";
        environment["FUNCTIONS_CORE_TOOLS_TELEMETRY_OPTOUT"] = "1";
        environment["Mongo__ConnectionString"] = SuiteDatabase.VerifiedAddress(address);
        environment["Mongo__DatabaseName"] = database;
        environment["FinTrack__LocalOwnerId"] = ownerId.ToString();
        environment["OutboxSweepSchedule"] = "0 */5 * * * *";
        environment["FxRates__BaseAddress"] = source == RateSource.Stub ? rates.ToString() : "http://127.0.0.1:9/";
        environment["FxRates__Timeout"] = source == RateSource.Stub ? "00:00:05" : "00:00:02";
        // At most 32 characters. Core Tools' own ID comes from the machine, so the timer would share its lock with a running app.
        environment["AzureFunctionsWebHost__hostid"] = "fintracke2e" + ownerId.ToString("N")[^12..];
    }
}
