using FinTrack.Tools.Migrate;

namespace FinTrack.Tools.IntegrationTests;

/// <summary>The command line of <c>FinTrack.Tools.Migrate</c> (plan 2 C23), read by hand: a wrong one stops with exit code 2 before anything is read.</summary>
public sealed class CommandLineTests
{
    [Fact]
    public void ADryRun_NeedsOnlyTheDatabase_AndConnectsToTheLocalReplicaSet()
    {
        var parsed = CommandLine.Parse(["accounts-from-budget", "--database", "fintrack_e2e_x"]);

        parsed.Arguments.ShouldBe(new MigrateArguments("fintrack_e2e_x", "mongodb://localhost:27017/?replicaSet=rs0", Apply: false, BackupFolder: null));
    }

    [Fact]
    public void AnApply_WithABackupAndAConnection_IsRead_InAnyOrder()
    {
        var parsed = CommandLine.Parse(["accounts-from-budget", "--backup", "D:/backups/x", "--apply", "--connection", "mongodb://other:27017", "--database", "db"]);

        parsed.Arguments.ShouldBe(new MigrateArguments("db", "mongodb://other:27017", Apply: true, BackupFolder: "D:/backups/x"));
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public void Help_PrintsTheUsage_WithExitCodeZero(string help)
    {
        var parsed = CommandLine.Parse([help]);

        (parsed.Arguments, parsed.ExitCode).ShouldBe((null, 0));
        parsed.Message.ShouldBe(CommandLine.Usage);
    }

    [Theory]
    [InlineData("no verb")]
    [InlineData("other-verb --database db")]
    [InlineData("accounts-from-budget")]
    [InlineData("accounts-from-budget --database")]
    [InlineData("accounts-from-budget --database --apply")]
    [InlineData("accounts-from-budget --database db --database other")]
    [InlineData("accounts-from-budget --database db --apply")]
    [InlineData("accounts-from-budget --database db --apply --apply --backup b")]
    [InlineData("accounts-from-budget --database db --force")]
    public void AWrongCommandLine_StopsWithExitCodeTwo_AndTheUsage(string line)
    {
        string[] args = line == "no verb" ? [] : line.Split(' ');

        var parsed = CommandLine.Parse(args);

        (parsed.Arguments, parsed.ExitCode).ShouldBe((null, CommandLine.UsageError));
        parsed.Message.ShouldNotBeNull().ShouldEndWith(CommandLine.Usage);
    }

    [Fact]
    public void AnApplyWithoutABackup_SaysWhatIsMissing()
    {
        var parsed = CommandLine.Parse(["accounts-from-budget", "--database", "db", "--apply"]);

        parsed.Message.ShouldNotBeNull().ShouldStartWith("--apply needs --backup <folder>");
    }

    [Fact]
    public void TheDatabase_HasNoDefault()
    {
        var parsed = CommandLine.Parse(["accounts-from-budget", "--connection", "mongodb://localhost:27017"]);

        parsed.Message.ShouldNotBeNull().ShouldStartWith("--database <name> is required; it has no default.");
    }
}
