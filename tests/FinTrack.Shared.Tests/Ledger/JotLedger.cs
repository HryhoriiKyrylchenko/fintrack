using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Shared.Tests.Ledger;

/// <summary>An entry of an invented journal that no context has: a line of text.</summary>
internal sealed record Jot(Guid Id, Guid? GroupId, string Text, DateTimeOffset RecordedAt) : IJournalWriteEntry<Jot>
{
    public OwnerId OwnerId => TestDocuments.Owner;

    public int SchemaVersion => 1;

    public bool HasSameContent(Jot other) => Id == other.Id && GroupId == other.GroupId && Text == other.Text;
}

/// <summary>The state of the invented journal; it notes in the log when it is asked for something stored, which only the repeat check does.</summary>
internal sealed record JotState(long Version, IReadOnlyList<Jot> Journal, List<string> Log) : IJournalWriteState<Jot>
{
    public Jot? FindEntry(Guid id)
    {
        Note();
        return Journal.FirstOrDefault(jot => jot.Id == id);
    }

    public int GroupSize(Guid groupId)
    {
        Note();
        return Journal.Count(jot => jot.GroupId == groupId);
    }

    private void Note()
    {
        if (Log.LastOrDefault() != "repeat")
        {
            Log.Add("repeat");
        }
    }
}

/// <summary>
/// The invented ledger with the writer a context would have: it keeps what was committed, and a test sets what each step answers. Every step
/// notes itself in <see cref="Log"/>.
/// </summary>
internal sealed class JotLedger : ILedger
{
    public const string ReusedCode = "jot.id_reused";

    public static readonly LedgerName Name = LedgerName.From("jots");

    public static readonly DateOnly Today = new(2026, 1, 16);

    public List<string> Log { get; } = [];

    public List<LedgerCommit> Commits { get; } = [];

    public List<Jot> Journal { get; } = [];

    public long Version { get; set; } = 7;

    /// <summary>The caller's token, and the tokens that the steps received.</summary>
    public CancellationToken Token { get; set; } = TestContext.Current.CancellationToken;

    public List<CancellationToken> Tokens { get; } = [];

    /// <summary>The moment of recording; a test moves it to send a repeat later than the first write.</summary>
    public DateTimeOffset Now { get; set; } = TestDocuments.Now;

    public AppError? LoadFailure { get; set; }

    public AppError? TodayFailure { get; set; }

    public AppError? DraftFailure { get; set; }

    public AppError? RulesFailure { get; set; }

    /// <summary>Why the entry at a position cannot be built.</summary>
    public Dictionary<int, AppError[]> Refusals { get; } = [];

    public bool ListRefusalsOnce { get; set; }

    public AppError? ReplayFailure { get; set; }

    public bool HasReplayChecks { get; set; } = true;

    /// <summary>Another write lands before the commit.</summary>
    public bool Conflict { get; set; }

    public List<IMutableDocument> Saves { get; } = [];

    /// <summary>Changes the built entries, for a draft with a bug.</summary>
    public Func<IReadOnlyList<Jot>, IReadOnlyList<Jot>> Distort { get; set; } = jots => jots;

    public JournalWriteInput<JotState>? Input { get; private set; }

    public IReadOnlyList<Jot>? Replayed { get; private set; }

    /// <summary>Sends a command through the path: one jot per ID, with the text at its position.</summary>
    public ValueTask<Result> WriteAsync(IReadOnlyList<Guid> ids, Guid? groupId, params string[] texts) =>
        Path().WriteAsync(ids, groupId, input => Draft(input, texts), Token);

    public JournalWritePath<Jot, JotState> Path() => new(this, Name, ReusedCode, LoadAsync, TodayAsync);

    public Task<long> GetVersionAsync(LedgerName ledger, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The state's loader reads the version, never the path.");

    public Task<Result<LedgerCommitted>> CommitAsync(LedgerCommit commit, CancellationToken cancellationToken)
    {
        Log.Add("commit");
        Tokens.Add(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (Conflict || commit.ExpectedVersion != Version)
        {
            return Task.FromResult(Result.Fail<LedgerCommitted>(AppError.Conflict(ErrorCodes.ConcurrencyConflict)));
        }

        Commits.Add(commit);
        Journal.AddRange(commit.Appends.Cast<Jot>());
        Version++;
        return Task.FromResult(Result.Ok(new LedgerCommitted(Version, AlreadyHandled: false)));
    }

    private Task<Result<JotState>> LoadAsync(CancellationToken cancellationToken)
    {
        Log.Add("load");
        Tokens.Add(cancellationToken);
        return Task.FromResult(LoadFailure is { } failure ? Result.Fail<JotState>(failure) : Result.Ok(new JotState(Version, [.. Journal], Log)));
    }

    private Task<Result<JournalWriteMoment>> TodayAsync(JotState state, CancellationToken cancellationToken)
    {
        Log.Add("today");
        Tokens.Add(cancellationToken);
        return Task.FromResult(TodayFailure is { } failure ? Result.Fail<JournalWriteMoment>(failure) : Result.Ok(new JournalWriteMoment(Today, Now)));
    }

    private Result<JournalWriteDraft<Jot>> Draft(JournalWriteInput<JotState> input, string[] texts)
    {
        Log.Add("draft");
        Input = input;
        if (DraftFailure is { } failure)
        {
            return Result.Fail<JournalWriteDraft<Jot>>(failure);
        }

        var jots = Distort([.. input.EntryIds.Select((id, index) => new Jot(id.Value, input.GroupId, texts[index], input.Now))]);
        return Result.Ok(new JournalWriteDraft<Jot>(
            [.. jots.Select((jot, index) => Refusals.TryGetValue(index, out var refusals) ? Result.Fail<Jot>(refusals) : Result.Ok(jot))],
            RulesFailure is { } broken ? Result.Fail(broken) : Result.Ok(),
            HasReplayChecks ? CheckReplay : null,
            Saves,
            ListRefusalsOnce));
    }

    private Result CheckReplay(IReadOnlyList<Jot> written)
    {
        Log.Add("replay");
        Replayed = written;
        return ReplayFailure is { } failure ? Result.Fail(failure) : Result.Ok();
    }
}

/// <summary>Version 7 UUIDs by number, so a failing sample can be read and repeated.</summary>
internal static class JotIds
{
    public static Guid Entry(int number) => Guid.Parse($"0193a1b2-c3d4-7e5f-8a9b-{number:x12}");

    public static Guid Group(int number) => Guid.Parse($"0193a1b2-c3d4-7e5f-9a9b-{number:x12}");

    public static IReadOnlyList<Guid> Entries(params int[] numbers) => [.. numbers.Select(Entry)];
}
