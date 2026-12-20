using FinTrack.Shared.Kernel.Time;
using FinTrack.Tools.Migrate.AccountsFromBudget;
using MongoDB.Driver;

namespace FinTrack.Tools.Migrate;

/// <summary>
/// The migration tool (plan 2 C23): <c>accounts-from-budget</c> moves a stage 2a database's accounts and balances to the Accounts context,
/// once. Only the developer runs it on <c>fintrack</c>, after a backup; agents use <c>fintrack_e2e_*</c> databases.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var parsed = CommandLine.Parse(args);
        if (parsed.Arguments is not { } arguments)
        {
            (parsed.ExitCode == 0 ? Console.Out : Console.Error).WriteLine(parsed.Message);
            return parsed.ExitCode;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, pressed) =>
        {
            // A cancelled transaction is aborted: nothing is written for the owner in progress.
            pressed.Cancel = true;
            cancellation.Cancel();
        };

        MongoClientSettings settings;
        try
        {
            settings = MongoClientSettings.FromConnectionString(arguments.Connection);
        }
        catch (MongoConfigurationException)
        {
            // The connection string is never printed: it may hold a password.
            Console.Error.WriteLine("--connection is not a valid MongoDB connection string.");
            return CommandLine.UsageError;
        }

        settings.ServerSelectionTimeout = TimeSpan.FromSeconds(10);
        using var client = new MongoClient(settings);
        var migration = new AccountsFromBudgetMigration(client, new BackupMarkerCheck(), new SystemClock(), Console.Out);

        try
        {
            return await migration.RunAsync(arguments, cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled. An owner whose transaction had not committed has nothing written.");
            return 1;
        }
        catch (Exception exception) when (exception is MongoException or TimeoutException)
        {
            Console.Error.WriteLine($"MongoDB could not be used ({exception.GetType().Name}). Is the server running as a replica set?");
            return 1;
        }
        catch (Exception exception)
        {
            // Only the type name: a message could quote stored content (2.7). An owner's transaction that had not committed wrote nothing.
            Console.Error.WriteLine($"Stopped by an unexpected fault ({exception.GetType().Name}). An owner whose transaction had not committed has nothing written.");
            return 1;
        }
    }
}
