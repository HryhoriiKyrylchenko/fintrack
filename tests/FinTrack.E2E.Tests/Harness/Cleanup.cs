namespace FinTrack.E2E.Tests.Harness;

/// <summary>
/// What a run has to undo, newest first. Every step runs, also after a failed start and when another step fails, so that no process
/// and no database is left behind. A step that must not run after a failed one says so itself (the drop, while the Api runs).
/// </summary>
internal sealed class Cleanup
{
    private readonly Stack<Func<Task>> steps = new();

    /// <summary>Whether a step has failed, for the steps that run after it.</summary>
    public bool Failed { get; private set; }

    /// <summary>Adds a step. Add it before the thing it undoes is started, or right after it exists.</summary>
    public void Add(Func<Task> step) => steps.Push(step);

    /// <summary>Runs <paramref name="start"/>; when it fails, undoes what was started and passes the failure on.</summary>
    public async Task StartAsync(Func<Task> start)
    {
        try
        {
            await start();
        }
        catch (Exception failure)
        {
            try
            {
                await RunAsync();
            }
            catch (AggregateException more)
            {
                IEnumerable<Exception> all = [failure, .. more.InnerExceptions];
                throw new AggregateException(all);
            }

            throw;
        }
    }

    /// <summary>Runs every step once and then throws what failed.</summary>
    public async Task RunAsync()
    {
        var failures = new List<Exception>();
        while (steps.TryPop(out var step))
        {
            try
            {
                await step();
            }
            catch (Exception failure)
            {
                Failed = true;
                failures.Add(failure);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException("The run did not clean up completely.", failures);
        }
    }
}
