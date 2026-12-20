using System.Text.Json;

namespace FinTrack.Tools.Migrate.AccountsFromBudget;

/// <summary>One stored <c>LedgerHead</c>, as the backup marker records it (plan 2 C23, step 18).</summary>
/// <param name="Collection">The heads collection, for example <c>budget_ledger_heads</c>.</param>
/// <param name="Id">The head's <c>_id</c>.</param>
/// <param name="Version">The head's version.</param>
internal sealed record LedgerHeadRecord(string Collection, Guid Id, long Version);

/// <summary>Whether a backup was accepted, and why not.</summary>
/// <param name="Accepted">Whether the backup is of this exact state.</param>
/// <param name="Reason">Why it was refused; empty when accepted. Never holds amounts, names or account IDs.</param>
internal sealed record BackupMarkerOutcome(bool Accepted, string Reason)
{
    public static BackupMarkerOutcome Accept() => new(true, string.Empty);

    public static BackupMarkerOutcome Refuse(string reason) => new(false, reason);
}

/// <summary>
/// The check that <c>--backup &lt;folder&gt;</c> is a backup of this exact state (plan 2 C23): its marker (<c>fintrack-backup.json</c>,
/// written by <c>scripts/backup-local.ps1</c>) names the same database, and its recorded <c>ledgerHeads</c> equal the
/// current heads; a marker without heads (made before step 18) is refused with a message.
/// </summary>
internal interface IBackupMarkerCheck
{
    /// <summary>Checks the backup in <paramref name="backupFolder"/> against <paramref name="database"/> and its current heads.</summary>
    /// <param name="backupFolder">The folder given with <c>--backup</c>.</param>
    /// <param name="database">The database being migrated.</param>
    /// <param name="currentHeads">Every document of every <c>*_ledger_heads</c> collection of the database, all owners, as read now.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    Task<BackupMarkerOutcome> CheckAsync(string backupFolder, string database, IReadOnlyList<LedgerHeadRecord> currentHeads, CancellationToken cancellationToken);
}

/// <summary>
/// The tool's backup check (plan 2 C23). The folder is a finished backup of <c>scripts/backup-local.ps1</c>: not a <c>.partial</c> folder,
/// with the dump folder of the database and the marker <c>fintrack-backup.json</c>. The marker names the same database (compared exactly)
/// and has <c>ledgerHeads</c>, <c>{ collection, id, version }</c> for every <c>*_ledger_heads</c> document when the backup was taken, which
/// equal the current heads exactly: the same set of collection and ID, each with the same version.
/// </summary>
/// <remarks>A refusal says which kind of mismatch it found and never prints head IDs, versions, amounts, names or account IDs.</remarks>
internal sealed class BackupMarkerCheck : IBackupMarkerCheck
{
    /// <summary>The marker's file name, as <c>backup-local.ps1</c> writes it.</summary>
    public const string MarkerName = "fintrack-backup.json";

    private const string NewBackup = "Make a new backup with the current scripts/backup-local.ps1 (stop the app first) and pass its folder.";

    /// <inheritdoc />
    public async Task<BackupMarkerOutcome> CheckAsync(string backupFolder, string database, IReadOnlyList<LedgerHeadRecord> currentHeads, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(backupFolder);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(currentHeads);

        if (!Directory.Exists(backupFolder))
        {
            return BackupMarkerOutcome.Refuse("The backup folder does not exist.");
        }

        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backupFolder));
        if (folder.EndsWith(".partial", StringComparison.OrdinalIgnoreCase))
        {
            return BackupMarkerOutcome.Refuse($"The backup folder is an unfinished backup (.partial). {NewBackup}");
        }

        var markerPath = Path.Combine(folder, MarkerName);
        if (!File.Exists(markerPath))
        {
            return BackupMarkerOutcome.Refuse($"The backup folder has no {MarkerName}; it was not made by scripts/backup-local.ps1. {NewBackup}");
        }

        string text;
        try
        {
            text = await File.ReadAllTextAsync(markerPath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return BackupMarkerOutcome.Refuse($"{MarkerName} cannot be read ({exception.GetType().Name}).");
        }

        var marker = Marker.Parse(text);
        if (marker.Error is { } error)
        {
            return BackupMarkerOutcome.Refuse($"{MarkerName} cannot be read: {error}. {NewBackup}");
        }

        if (!string.Equals(marker.Database, database, StringComparison.Ordinal))
        {
            return BackupMarkerOutcome.Refuse($"The backup is of the database '{marker.Database}', not '{database}'.");
        }

        if (!Directory.Exists(Path.Combine(folder, database)))
        {
            return BackupMarkerOutcome.Refuse($"The backup folder holds no dump of the database '{database}'. {NewBackup}");
        }

        if (marker.Heads is not { } recorded)
        {
            return BackupMarkerOutcome.Refuse(
                $"The backup's marker has no ledger heads: it was made by backup-local.ps1 before plan 2 step 18. {NewBackup}");
        }

        return CompareHeads(recorded, currentHeads);
    }

    // The same set of (collection, id), each with the same version; the reason names the kinds of mismatch with counts only.
    private static BackupMarkerOutcome CompareHeads(IReadOnlyList<LedgerHeadRecord> recorded, IReadOnlyList<LedgerHeadRecord> current)
    {
        var recordedByKey = recorded.ToDictionary(head => (head.Collection, head.Id), head => head.Version);
        var currentByKey = current.ToDictionary(head => (head.Collection, head.Id), head => head.Version);

        var missingNow = recordedByKey.Keys.Count(key => !currentByKey.ContainsKey(key));
        var notRecorded = currentByKey.Keys.Count(key => !recordedByKey.ContainsKey(key));
        var otherVersion = recordedByKey.Count(head => currentByKey.TryGetValue(head.Key, out var version) && version != head.Value);

        if (missingNow == 0 && notRecorded == 0 && otherVersion == 0)
        {
            return BackupMarkerOutcome.Accept();
        }

        var kinds = new List<string>();
        if (otherVersion > 0)
        {
            kinds.Add($"{otherVersion} ledger head(s) at another version");
        }

        if (notRecorded > 0)
        {
            kinds.Add($"{notRecorded} ledger head(s) in the database that the backup does not record");
        }

        if (missingNow > 0)
        {
            kinds.Add($"{missingNow} ledger head(s) recorded in the backup that the database no longer has");
        }

        return BackupMarkerOutcome.Refuse(
            $"The backup is not of the database's current state ({string.Join("; ", kinds)}): something was written after the backup, or it is " +
            $"another backup. {NewBackup}");
    }

    // The marker as backup-local.ps1 writes it, read strictly: database (string) and ledgerHeads (an array of { collection, id, version }),
    // or no ledgerHeads at all (a marker made before step 18). Other elements (createdAt, localName, mongodumpVersion) are not needed here.
    private sealed record Marker(string? Database, IReadOnlyList<LedgerHeadRecord>? Heads, string? Error)
    {
        public static Marker Parse(string text)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(text);
            }
            catch (JsonException)
            {
                return Invalid("it is not JSON");
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return Invalid("it is not a JSON object");
                }

                if (!root.TryGetProperty("database", out var databaseElement) || databaseElement.ValueKind != JsonValueKind.String)
                {
                    return Invalid("it names no database");
                }

                var database = databaseElement.GetString();
                if (!root.TryGetProperty("ledgerHeads", out var headsElement))
                {
                    return new Marker(database, null, null);
                }

                if (headsElement.ValueKind != JsonValueKind.Array)
                {
                    return Invalid("its ledgerHeads is not an array");
                }

                var heads = new List<LedgerHeadRecord>();
                foreach (var head in headsElement.EnumerateArray())
                {
                    if (ReadHead(head) is not { } record)
                    {
                        return Invalid("a ledger head is not { collection, id, version }");
                    }

                    heads.Add(record);
                }

                if (heads.DistinctBy(head => (head.Collection, head.Id)).Count() != heads.Count)
                {
                    return Invalid("it records a ledger head twice");
                }

                return new Marker(database, heads, null);
            }
        }

        private static Marker Invalid(string error) => new(null, null, error);

        private static LedgerHeadRecord? ReadHead(JsonElement head)
        {
            if (head.ValueKind != JsonValueKind.Object
                || !head.TryGetProperty("collection", out var collection) || collection.ValueKind != JsonValueKind.String
                || !head.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String
                || !head.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number)
            {
                return null;
            }

            var name = collection.GetString()!;
            if (!name.EndsWith("_ledger_heads", StringComparison.Ordinal)
                || !Guid.TryParseExact(id.GetString(), "D", out var guid)
                || !version.TryGetInt64(out var number))
            {
                return null;
            }

            return new LedgerHeadRecord(name, guid, number);
        }
    }
}
