namespace FinTrack.Tools.Migrate;

/// <summary>What the developer asked for on the command line (plan 2 C23).</summary>
/// <param name="Database">The database to migrate; there is no default.</param>
/// <param name="Connection">The MongoDB connection string; by default the local single-node replica set.</param>
/// <param name="Apply">Whether to write; without it the run is a dry run that writes nothing.</param>
/// <param name="BackupFolder">The backup made by <c>scripts/backup-local.ps1</c> right before; required with <see cref="Apply"/>.</param>
internal sealed record MigrateArguments(string Database, string Connection, bool Apply, string? BackupFolder);

/// <summary>The result of reading the command line: the arguments, or a text to print with the exit code to return.</summary>
/// <param name="Arguments">The arguments, or <c>null</c> when the run stops here.</param>
/// <param name="ExitCode">0 for <c>--help</c>, <see cref="CommandLine.UsageError"/> for a wrong command line.</param>
/// <param name="Message">What to print when the run stops here.</param>
internal sealed record ParsedCommandLine(MigrateArguments? Arguments, int ExitCode, string? Message);

/// <summary>
/// Reads the command line by hand (no command-line package):
/// <c>accounts-from-budget --database &lt;name&gt; [--connection &lt;uri&gt;] [--apply --backup &lt;folder&gt;]</c>.
/// </summary>
/// <remarks>
/// Exit codes of the tool: 0 when every check passed or there was nothing to do (and for <c>--help</c>); 1 when an owner was refused, a
/// check failed or the database could not be used; 2 (<see cref="UsageError"/>) when the command line is wrong, before anything is read.
/// </remarks>
internal static class CommandLine
{
    /// <summary>The only verb.</summary>
    public const string Verb = "accounts-from-budget";

    /// <summary>The local single-node replica set (docs/LOCAL-SETUP.md).</summary>
    public const string DefaultConnection = "mongodb://localhost:27017/?replicaSet=rs0";

    /// <summary>The exit code of a wrong command line.</summary>
    public const int UsageError = 2;

    /// <summary>How to call the tool.</summary>
    public const string Usage =
        "Usage: FinTrack.Tools.Migrate accounts-from-budget --database <name> [--connection <uri>] [--apply --backup <folder>]\n" +
        "\n" +
        "Moves a stage 2a database's accounts and balance observations from Budget to the Accounts context, once (plan 2 C23).\n" +
        "  --database <name>    the database to migrate (required, no default)\n" +
        "  --connection <uri>   the MongoDB connection string (default: " + DefaultConnection + ")\n" +
        "  --apply              write; without it the run is a dry run that writes nothing\n" +
        "  --backup <folder>    the backup made by scripts/backup-local.ps1 of this database, right before (required with --apply)\n" +
        "\n" +
        "Exit codes: 0 every check passed or nothing to do; 1 an owner was refused or a check failed; 2 wrong command line.";

    private const string DatabaseOption = "--database";
    private const string ConnectionOption = "--connection";
    private const string ApplyOption = "--apply";
    private const string BackupOption = "--backup";

    /// <summary>Reads <paramref name="args"/>.</summary>
    public static ParsedCommandLine Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count == 0)
        {
            return Wrong("No verb given.");
        }

        if (IsHelp(args[0]))
        {
            return new ParsedCommandLine(null, 0, Usage);
        }

        if (!string.Equals(args[0], Verb, StringComparison.Ordinal))
        {
            return Wrong($"Unknown verb '{args[0]}'.");
        }

        string? database = null;
        string? connection = null;
        string? backup = null;
        var apply = false;

        for (var index = 1; index < args.Count; index++)
        {
            var option = args[index];
            if (IsHelp(option))
            {
                return new ParsedCommandLine(null, 0, Usage);
            }

            if (option == ApplyOption)
            {
                if (apply)
                {
                    return Wrong($"{ApplyOption} is given twice.");
                }

                apply = true;
                continue;
            }

            if (option is not (DatabaseOption or ConnectionOption or BackupOption))
            {
                return Wrong($"Unknown option '{option}'.");
            }

            if (index + 1 >= args.Count || args[index + 1].StartsWith("--", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(args[index + 1]))
            {
                return Wrong($"{option} needs a value.");
            }

            var value = args[++index];
            var alreadyGiven = option switch
            {
                DatabaseOption => database is not null,
                ConnectionOption => connection is not null,
                _ => backup is not null,
            };
            if (alreadyGiven)
            {
                return Wrong($"{option} is given twice.");
            }

            switch (option)
            {
                case DatabaseOption:
                    database = value;
                    break;
                case ConnectionOption:
                    connection = value;
                    break;
                default:
                    backup = value;
                    break;
            }
        }

        if (database is null)
        {
            return Wrong($"{DatabaseOption} <name> is required; it has no default.");
        }

        if (apply && backup is null)
        {
            return Wrong($"{ApplyOption} needs {BackupOption} <folder>: the backup of this database made by scripts/backup-local.ps1 right before.");
        }

        return new ParsedCommandLine(new MigrateArguments(database, connection ?? DefaultConnection, apply, backup), 0, null);
    }

    private static bool IsHelp(string argument) => argument is "--help" or "-h" or "help";

    private static ParsedCommandLine Wrong(string reason) => new(null, UsageError, reason + "\n\n" + Usage);
}
