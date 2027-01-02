using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Shared.Kernel.Ledger;

/// <summary>
/// The one order in which a command writes journal entries, for every context (ARCHITECTURE 2.3, plan 2c E19), for one entry or several
/// written together (plan 1b B15). <see cref="WriteAsync"/> is the order; each context gives its own functions for loading, "today", the
/// draft and the replay checks, and keeps its own rules and error codes.
/// </summary>
/// <remarks>
/// <para>
/// A repeat (invariant 13): when any of the command's entry IDs exists, or its group ID is already stored, the command writes nothing. It
/// succeeds if every entry exists with the same content (group included) and the stored group holds exactly these entries; otherwise it
/// fails with the context's code for a reused ID. So a changed entry, a part of a stored group, a group extended by new entries and new
/// entries under a stored group ID are all refused. A repeat is recognised before any rule, because it was valid when written.
/// </para>
/// <para>
/// Nothing has a side effect before the commit, which is the last step: a <c>concurrency.conflict</c> from it is passed on, and the
/// pipeline runs the whole handler again.
/// </para>
/// </remarks>
/// <typeparam name="TEntry">The context's base type of its entries.</typeparam>
/// <typeparam name="TState">The context's loaded state.</typeparam>
/// <param name="ledger">Commits the entries.</param>
/// <param name="name">The context's ledger.</param>
/// <param name="idReusedCode">The context's own code for an ID or a group ID that is stored with other content.</param>
/// <param name="load">Loads one consistent state, the ledger version first (rule 7).</param>
/// <param name="today">Today in the owner's time zone and the moment of recording, asked once, after loading.</param>
public sealed class JournalWritePath<TEntry, TState>(
    ILedger ledger,
    LedgerName name,
    string idReusedCode,
    Func<CancellationToken, Task<Result<TState>>> load,
    Func<TState, CancellationToken, Task<Result<JournalWriteMoment>>> today)
    where TEntry : class, IJournalWriteEntry<TEntry>
    where TState : class, IJournalWriteState<TEntry>
{
    /// <summary>Writes the entries that <paramref name="draft"/> makes, in one commit, after every check.</summary>
    /// <param name="entryIds">The command's entry IDs, one per entry, distinct, in the order the draft builds the entries.</param>
    /// <param name="groupId">The command's group ID; required for several entries (the validators require it), <c>null</c> or a group for one.</param>
    /// <param name="draft">Resolves the targets and builds the entries, each with the command's group; fails for an unknown target.</param>
    /// <param name="cancellationToken">Cancels the reads and the commit.</param>
    /// <exception cref="ArgumentException">No entry ID, a repeated entry ID, or several entries without a group (bugs: the validators keep them out).</exception>
    /// <exception cref="InvalidOperationException">The draft's entries do not have the given IDs, in order, and group (a bug).</exception>
    public async ValueTask<Result> WriteAsync(
        IReadOnlyList<Guid> entryIds,
        Guid? groupId,
        Func<JournalWriteInput<TState>, Result<JournalWriteDraft<TEntry>>> draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entryIds);
        ArgumentNullException.ThrowIfNull(draft);

        // 1. The client's IDs: their shape (a bug), then version 7 for each, the group's too.
        CheckShape(entryIds, groupId);
        if (!entryIds.All(UuidV7.IsValid) || (groupId is { } group && !UuidV7.IsValid(group)))
        {
            return Result.Fail(AppError.Validation(ErrorCodes.IdInvalid));
        }

        // 2. One consistent state.
        var loaded = await load(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult();
        }

        // 3. Today, and the moment of recording.
        var state = loaded.Value;
        var moment = await today(state, cancellationToken).ConfigureAwait(false);
        if (moment.IsFailed)
        {
            return moment.ToResult();
        }

        // 4. The command's draft: the entries, its rules, what to save with them.
        var input = new JournalWriteInput<TState>(state, [.. entryIds.Select(JournalEntryId.From)], groupId, moment.Value.Today, moment.Value.Now);
        var drafted = draft(input);
        if (drafted.IsFailed)
        {
            return drafted.ToResult();
        }

        // 5. The draft matches the command's IDs (anything else is a bug).
        var (entries, rules, checkReplay, saves, listRefusalsOnce) = drafted.Value;
        CheckDraft(entries, entryIds, groupId);

        // 6. A repeat, before any rule.
        if (IsRepeatCandidate(state, entryIds, groupId))
        {
            return IsRepeat(state, entries, entryIds, groupId)
                ? Result.Ok()
                : Result.Fail(AppError.Conflict(idReusedCode));
        }

        // 7. The command's rules.
        if (rules.IsFailed)
        {
            return rules;
        }

        // 8. The entries' own rules.
        var built = OwnRules(entries, listRefusalsOnce);
        if (built.IsFailed)
        {
            return built;
        }

        // 9. The context's checks on a replay with every new entry.
        IReadOnlyList<TEntry> written = [.. entries.Select(entry => entry.Value)];
        var replayed = checkReplay is null ? Result.Ok() : checkReplay(written);
        if (replayed.IsFailed)
        {
            return replayed;
        }

        // 10. One commit, under the version that was read.
        var commit = new LedgerCommit(name, state.Version, appends: written, saves: saves);
        return (await ledger.CommitAsync(commit, cancellationToken).ConfigureAwait(false)).ToResult();
    }

    private static void CheckShape(IReadOnlyList<Guid> entryIds, Guid? groupId)
    {
        if (entryIds.Count == 0)
        {
            throw new ArgumentException("A command writes at least one entry.", nameof(entryIds));
        }

        if (entryIds.Distinct().Count() != entryIds.Count)
        {
            throw new ArgumentException("Every entry of a command has its own ID; the validators reject a repeated one.", nameof(entryIds));
        }

        if (entryIds.Count > 1 && groupId is null)
        {
            throw new ArgumentException("A command that writes several entries carries a group ID; the validators require one.", nameof(groupId));
        }
    }

    // Every built entry has the ID at its position and the command's group: anything else is a bug in the command's draft.
    private static void CheckDraft(IReadOnlyList<Result<TEntry>> entries, IReadOnlyList<Guid> entryIds, Guid? groupId)
    {
        var matches = entries.Count == entryIds.Count
            && entries.Select((entry, index) => entry.IsFailed || (entry.Value.Id == entryIds[index] && entry.Value.GroupId == groupId)).All(match => match);
        if (!matches)
        {
            throw new InvalidOperationException("The draft's entries must have the command's entry IDs, in order, and its group.");
        }
    }

    private static bool IsRepeatCandidate(TState state, IReadOnlyList<Guid> entryIds, Guid? groupId) =>
        entryIds.Any(id => state.FindEntry(id) is not null) || (groupId is { } group && state.GroupSize(group) > 0);

    // The same command again: every entry stored with the same content (its group included), and nothing else in the group.
    private static bool IsRepeat(TState state, IReadOnlyList<Result<TEntry>> entries, IReadOnlyList<Guid> entryIds, Guid? groupId) =>
        entries.Select((entry, index) => entry.IsSuccess && state.FindEntry(entryIds[index]) is { } stored && stored.HasSameContent(entry.Value)).All(same => same)
        && (groupId is not { } group || state.GroupSize(group) == entryIds.Count);

    // Every refusal of every entry, the first entry's first; each one once when the draft asks for it.
    private static Result OwnRules(IReadOnlyList<Result<TEntry>> entries, bool listOnce)
    {
        var merged = Result.Merge([.. entries.Select(entry => entry.ToResult())]);
        return listOnce && merged.IsFailed
            ? Result.Fail(merged.Errors.DistinctBy(ErrorKey))
            : merged;
    }

    // Two refusals are the same when code, kind and every parameter are.
    private static string ErrorKey(IError error) =>
        error is AppError appError
            ? $"{appError.Code}|{appError.Kind}|{string.Join(';', appError.Parameters.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value}"))}"
            : error.Message;
}

/// <summary>When a command writes: both values belong together, so a context gives them in one answer.</summary>
/// <param name="Today">Today in the owner's time zone.</param>
/// <param name="Now">Now, from the clock: the entries' <c>RecordedAt</c>.</param>
public sealed record JournalWriteMoment(DateOnly Today, DateTimeOffset Now);

/// <summary>What a command's draft gets.</summary>
/// <param name="State">The state the command is checked against.</param>
/// <param name="EntryIds">The new entries' IDs, in the order the draft builds the entries.</param>
/// <param name="GroupId">The command's group, set on each of its entries; <c>null</c> for an entry written alone.</param>
/// <param name="Today">Today in the owner's time zone.</param>
/// <param name="Now">Now, from the clock: the entries' <c>RecordedAt</c>.</param>
public sealed record JournalWriteInput<TState>(TState State, IReadOnlyList<JournalEntryId> EntryIds, Guid? GroupId, DateOnly Today, DateTimeOffset Now);

/// <summary>A command's draft: the entries it would write (or why each cannot be built), its rules, and what its context adds.</summary>
/// <param name="Entries">One per entry ID of the command, in order: the built entry, or the entry's own rule failures.</param>
/// <param name="Rules">The command's rules about what the entries name (an archived bucket or account, a currency).</param>
/// <param name="CheckReplay">
/// The context's checks on a replay that includes the new entries, which it gets in order; the first broken one is the answer.
/// <c>null</c> for a context that has none. It has no default, so that no context leaves its checks out by accident.
/// </param>
/// <param name="Saves">Mutable documents to save in the same commit: the ones that the draft created; <c>null</c> or empty for none.</param>
/// <param name="ListRefusalsOnce">
/// Whether the same refusal of several entries (code, kind and parameters) is listed once, for a command whose lines share their months or date.
/// </param>
public sealed record JournalWriteDraft<TEntry>(
    IReadOnlyList<Result<TEntry>> Entries,
    Result Rules,
    Func<IReadOnlyList<TEntry>, Result>? CheckReplay,
    IReadOnlyList<IMutableDocument>? Saves = null,
    bool ListRefusalsOnce = false)
    where TEntry : class;
