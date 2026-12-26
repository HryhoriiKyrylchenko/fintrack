using FinTrack.Budget.Contracts.V1.Journal;
using FinTrack.Web.Reports;
using FinTrack.Web.Resources;

namespace FinTrack.Web.Journal;

/// <summary>
/// The pages the Journal screen has loaded (plan 2 step 31). Each change of filter starts a new load with <see cref="Restart"/>;
/// only the newest one may change anything here, so a late answer (its error too) is dropped, also after the page is left (<see cref="End"/>).
/// </summary>
public sealed class JournalFeed(JournalClient client)
{
    private List<JournalEntryDto>? entries;
    private readonly LatestLoad loads = new();
    private int newest;

    /// <summary>The entries loaded so far, newest first; <c>null</c> until the first page arrives.</summary>
    public IReadOnlyList<JournalEntryDto>? Entries => entries;

    /// <summary>The cursor of the next page, or <c>null</c> when there is none.</summary>
    public string? NextCursor { get; private set; }

    /// <summary>Why the current load failed, or <c>null</c>.</summary>
    public ErrorInfo? Error { get; private set; }

    /// <summary>Whether a further page of the current load is being read.</summary>
    public bool LoadingMore { get; private set; }

    /// <summary>Forgets what was loaded and starts a new load; returns its number.</summary>
    public int Restart()
    {
        entries = null;
        NextCursor = null;
        Error = null;
        LoadingMore = false;
        return newest = loads.Begin();
    }

    /// <summary>Whether no newer load has started since <paramref name="load"/> and the page is still open.</summary>
    public bool IsCurrent(int load) => loads.IsLatest(load);

    /// <summary>Makes every load stale: the page is left.</summary>
    public void End() => loads.End();

    /// <summary>Records why <paramref name="load"/> failed.</summary>
    public void Fail(int load, ErrorInfo error)
    {
        if (IsCurrent(load))
        {
            Error = error;
        }
    }

    /// <summary>Ends <paramref name="load"/> with no entries, without asking (a period that cannot be asked for).</summary>
    public void ShowNothing(int load)
    {
        if (IsCurrent(load))
        {
            entries = [];
        }
    }

    /// <summary>Reads the next page of <paramref name="load"/> and adds its entries.</summary>
    public async Task ReadPageAsync(int load, JournalFilter filter)
    {
        var page = await client.PageAsync(filter, NextCursor, CancellationToken.None);
        if (!IsCurrent(load))
        {
            return;
        }

        if (page.Value is not { } loaded)
        {
            Error = ErrorInfo.From(page);
            return;
        }

        (entries ??= []).AddRange(loaded.Entries);
        NextCursor = loaded.NextCursor;
    }

    /// <summary>Reads one more page of the current load, unless there is none or one is being read already.</summary>
    public async Task ReadMoreAsync(JournalFilter filter)
    {
        // Without a cursor the Api would answer the first page again, and its entries would be listed twice.
        if (LoadingMore || NextCursor is null)
        {
            return;
        }

        var load = newest;
        LoadingMore = true;
        await ReadPageAsync(load, filter);
        if (IsCurrent(load))
        {
            LoadingMore = false;
        }
    }
}
