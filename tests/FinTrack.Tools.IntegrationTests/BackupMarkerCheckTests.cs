using System.Globalization;
using System.Text;
using FinTrack.Accounts.Infrastructure;
using FinTrack.Tools.Migrate.AccountsFromBudget;

namespace FinTrack.Tools.IntegrationTests;

/// <summary>
/// The real backup check of <c>--apply --backup &lt;folder&gt;</c> (plan 2 C23): the marker <c>fintrack-backup.json</c> that
/// <c>scripts/backup-local.ps1</c> writes must name the same database and record exactly the current ledger heads. Every refusal ends the
/// run with exit code 1 and nothing written; a matching backup lets the apply run to the end.
/// </summary>
public sealed class BackupMarkerCheckTests : IAsyncLifetime
{
    private readonly StageTwoADatabase database = new();
    private readonly string root = Path.Combine(Path.GetTempPath(), $"fintrack_tools_backup_{Guid.NewGuid():N}");
    private SeededOwner first = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await database.InitializeAsync(Cancellation);
        first = await database.SeedOwnerAsync(Cancellation);
        await database.SeedOwnerAsync(Cancellation);
        Directory.CreateDirectory(root);
    }

    public async ValueTask DisposeAsync()
    {
        Directory.Delete(root, recursive: true);
        await database.DisposeAsync();
    }

    [Fact]
    public void TheMarkerWrittenHere_IsTheTextBackupLocalWrites()
    {
        // The output of backup-local.ps1's New-MarkerText for these values (PowerShell 7 ConvertTo-Json: two-space indent, LF, final LF).
        const string Script =
            "{\n" +
            "  \"database\": \"fintrack_x\",\n" +
            "  \"createdAt\": \"2026-12-20T17:00:40Z\",\n" +
            "  \"localName\": \"2026-12-20_1430\",\n" +
            "  \"mongodumpVersion\": \"100.10.0\",\n" +
            "  \"ledgerHeads\": [\n" +
            "    {\n" +
            "      \"collection\": \"accounts_ledger_heads\",\n" +
            "      \"id\": \"0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b\",\n" +
            "      \"version\": 1\n" +
            "    },\n" +
            "    {\n" +
            "      \"collection\": \"budget_ledger_heads\",\n" +
            "      \"id\": \"0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5c\",\n" +
            "      \"version\": 12\n" +
            "    }\n" +
            "  ]\n" +
            "}\n";

        MarkerText("fintrack_x", "2026-12-20T17:00:40Z", "2026-12-20_1430",
        [
            new LedgerHeadRecord("accounts_ledger_heads", Guid.Parse("0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b"), 1),
            new LedgerHeadRecord("budget_ledger_heads", Guid.Parse("0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5c"), 12),
        ]).ShouldBe(Script);
    }

    [Fact]
    public async Task ABackupOfTheCurrentState_IsAccepted_AndTheApplyRunsToTheEnd()
    {
        var folder = await BackupAsync(database.Name, await CurrentHeadsAsync());
        var output = new StringWriter();

        (await RunAsync(folder, output)).ShouldBe(0);

        var report = output.ToString();
        report.ShouldContain("Backup accepted:");
        report.ShouldContain("migrated 2");
        report.ShouldNotContain("[FAIL]");
        (await database.FindAsync(AccountsCollections.Accounts, first.Owner, Cancellation)).Count.ShouldBe(first.Accounts.Count);
    }

    [Fact]
    public async Task ABackupWithTheHeadsInAnotherOrder_IsAccepted()
    {
        var folder = await BackupAsync(database.Name, [.. (await CurrentHeadsAsync()).Reverse()]);

        (await RunAsync(folder, new StringWriter())).ShouldBe(0);
    }

    [Fact]
    public async Task ABackupOfAnotherDatabase_IsRefused_AndNothingIsWritten()
    {
        var folder = await BackupAsync("fintrack_other", await CurrentHeadsAsync());

        await ShouldRefuseAsync(folder, $"The backup is of the database 'fintrack_other', not '{database.Name}'.");
    }

    [Fact]
    public async Task ABackupWithAHeadAtAnotherVersion_IsRefused_WithoutItsIdOrVersion_AndNothingIsWritten()
    {
        var heads = await CurrentHeadsAsync();
        var changed = heads[0] with { Version = heads[0].Version - 1 };
        var folder = await BackupAsync(database.Name, [changed, .. heads.Skip(1)]);

        var report = await ShouldRefuseAsync(folder, "1 ledger head(s) at another version");

        report.ShouldContain("something was written after the backup");
        foreach (var head in heads)
        {
            report.ShouldNotContain(head.Id.ToString("D"));
        }
    }

    [Fact]
    public async Task ABackupWithoutAHeadTheDatabaseHas_IsRefused_AndNothingIsWritten()
    {
        var folder = await BackupAsync(database.Name, [.. (await CurrentHeadsAsync()).Skip(1)]);

        await ShouldRefuseAsync(folder, "1 ledger head(s) in the database that the backup does not record");
    }

    [Fact]
    public async Task ABackupWithAHeadTheDatabaseNoLongerHas_IsRefused_AndNothingIsWritten()
    {
        var extra = new LedgerHeadRecord(MigrationCollections.AccountsHeads, Guid.CreateVersion7(), 1);
        var folder = await BackupAsync(database.Name, [.. await CurrentHeadsAsync(), extra]);

        await ShouldRefuseAsync(folder, "1 ledger head(s) recorded in the backup that the database no longer has");
    }

    [Fact]
    public async Task ABackupWithoutLedgerHeads_MadeBeforeStep18_IsRefused_WithTheWayToANewOne()
    {
        // The marker backup-local.ps1 wrote before step 18.
        var folder = await FolderAsync(
            "{\n" +
            $"  \"database\": \"{database.Name}\",\n" +
            "  \"createdAt\": \"2026-01-15T08:30:00Z\",\n" +
            "  \"localName\": \"2026-01-15_0930\",\n" +
            "  \"mongodumpVersion\": \"100.10.0\"\n" +
            "}\n");

        var report = await ShouldRefuseAsync(folder, "The backup's marker has no ledger heads: it was made by backup-local.ps1 before plan 2 step 18.");

        report.ShouldContain("Make a new backup with the current scripts/backup-local.ps1");
    }

    [Fact]
    public async Task AFolderThatDoesNotExist_IsRefused_AndNothingIsWritten() =>
        await ShouldRefuseAsync(Path.Combine(root, "missing"), "The backup folder does not exist.");

    [Fact]
    public async Task AFolderWithoutAMarker_IsRefused_AndNothingIsWritten()
    {
        var folder = Path.Combine(root, "2026-01-15_0930");
        Directory.CreateDirectory(Path.Combine(folder, database.Name));

        await ShouldRefuseAsync(folder, "The backup folder has no fintrack-backup.json");
    }

    [Theory]
    [InlineData("not json", "it is not JSON")]
    [InlineData("[]", "it is not a JSON object")]
    [InlineData("{\"createdAt\":\"2026-01-15T08:30:00Z\",\"ledgerHeads\":[]}", "it names no database")]
    [InlineData("{\"database\":\"{db}\",\"ledgerHeads\":{}}", "its ledgerHeads is not an array")]
    [InlineData("{\"database\":\"{db}\",\"ledgerHeads\":[{\"collection\":\"budget_ledger_heads\",\"id\":\"x\",\"version\":1}]}", "a ledger head is not { collection, id, version }")]
    [InlineData("{\"database\":\"{db}\",\"ledgerHeads\":[{\"collection\":\"budget_ledger_heads\",\"id\":\"0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b\",\"version\":\"1\"}]}", "a ledger head is not { collection, id, version }")]
    [InlineData("{\"database\":\"{db}\",\"ledgerHeads\":[{\"collection\":\"budget_journal\",\"id\":\"0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b\",\"version\":1}]}", "a ledger head is not { collection, id, version }")]
    [InlineData("{\"database\":\"{db}\",\"ledgerHeads\":[{\"collection\":\"budget_ledger_heads\",\"id\":\"0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b\"}]}", "a ledger head is not { collection, id, version }")]
    [InlineData("{\"database\":\"{db}\",\"ledgerHeads\":[{\"collection\":\"budget_ledger_heads\",\"id\":\"0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b\",\"version\":1},{\"collection\":\"budget_ledger_heads\",\"id\":\"0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b\",\"version\":1}]}", "it records a ledger head twice")]
    public async Task AnUnreadableMarker_IsRefused_AndNothingIsWritten(string marker, string reason)
    {
        var folder = await FolderAsync(marker.Replace("{db}", database.Name, StringComparison.Ordinal));

        await ShouldRefuseAsync(folder, $"fintrack-backup.json cannot be read: {reason}.");
    }

    [Fact]
    public async Task AnUnfinishedBackup_IsRefused_AndNothingIsWritten()
    {
        var folder = await BackupAsync(database.Name, await CurrentHeadsAsync(), "2026-01-15_0930.partial");

        await ShouldRefuseAsync(folder, "The backup folder is an unfinished backup (.partial).");
    }

    [Fact]
    public async Task AMarkerWithoutTheDatabasesDump_IsRefused_AndNothingIsWritten()
    {
        var folder = Path.Combine(root, "2026-01-15_0930");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(
            Path.Combine(folder, BackupMarkerCheck.MarkerName),
            MarkerText(database.Name, "2026-01-15T08:30:00Z", "2026-01-15_0930", await CurrentHeadsAsync()),
            Cancellation);

        await ShouldRefuseAsync(folder, $"The backup folder holds no dump of the database '{database.Name}'.");
    }

    // The marker as backup-local.ps1's New-MarkerText writes it (pinned by TheMarkerWrittenHere_IsTheTextBackupLocalWrites).
    private static string MarkerText(string databaseName, string createdAt, string localName, IReadOnlyList<LedgerHeadRecord> heads)
    {
        var text = new StringBuilder();
        text.Append("{\n");
        text.Append(CultureInfo.InvariantCulture, $"  \"database\": \"{databaseName}\",\n");
        text.Append(CultureInfo.InvariantCulture, $"  \"createdAt\": \"{createdAt}\",\n");
        text.Append(CultureInfo.InvariantCulture, $"  \"localName\": \"{localName}\",\n");
        text.Append("  \"mongodumpVersion\": \"100.10.0\",\n");
        if (heads.Count == 0)
        {
            text.Append("  \"ledgerHeads\": []\n");
        }
        else
        {
            text.Append("  \"ledgerHeads\": [\n");
            for (var index = 0; index < heads.Count; index++)
            {
                var head = heads[index];
                text.Append("    {\n");
                text.Append(CultureInfo.InvariantCulture, $"      \"collection\": \"{head.Collection}\",\n");
                text.Append(CultureInfo.InvariantCulture, $"      \"id\": \"{head.Id:D}\",\n");
                text.Append(CultureInfo.InvariantCulture, $"      \"version\": {head.Version}\n");
                text.Append(index == heads.Count - 1 ? "    }\n" : "    },\n");
            }

            text.Append("  ]\n");
        }

        text.Append("}\n");
        return text.ToString();
    }

    private async Task<IReadOnlyList<LedgerHeadRecord>> CurrentHeadsAsync()
    {
        var heads = await AccountsFromBudgetMigration.ReadAllHeadsAsync(database.Database, Cancellation);
        heads.Count.ShouldBe(2);
        return heads;
    }

    // A backup folder as backup-local.ps1 leaves it: the dump folder of the database (its content is not read) and the marker.
    private async Task<string> BackupAsync(string databaseName, IReadOnlyList<LedgerHeadRecord> heads, string name = "2026-01-15_0930")
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(folder, database.Name));
        await File.WriteAllTextAsync(Path.Combine(folder, BackupMarkerCheck.MarkerName), MarkerText(databaseName, "2026-01-15T08:30:00Z", name, heads), Cancellation);
        return folder;
    }

    private async Task<string> FolderAsync(string marker)
    {
        var folder = Path.Combine(root, "2026-01-15_0930");
        Directory.CreateDirectory(Path.Combine(folder, database.Name));
        await File.WriteAllTextAsync(Path.Combine(folder, BackupMarkerCheck.MarkerName), marker, Cancellation);
        return folder;
    }

    private Task<int> RunAsync(string folder, TextWriter output) =>
        database.Migration(output, new BackupMarkerCheck()).RunAsync(database.Arguments(apply: true) with { BackupFolder = folder }, Cancellation);

    private async Task<string> ShouldRefuseAsync(string folder, string reason)
    {
        var before = await database.DumpAsync(Cancellation);
        var output = new StringWriter();

        (await RunAsync(folder, output)).ShouldBe(1);

        (await database.DumpAsync(Cancellation)).ShouldBe(before);
        var report = output.ToString();
        report.ShouldContain("Backup refused: ");
        report.ShouldContain(reason);
        report.ShouldContain("Nothing done.");
        report.ShouldNotContain("Owner ");
        return report;
    }
}
