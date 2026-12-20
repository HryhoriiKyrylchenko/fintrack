using FinTrack.Budget.Contracts.V1.Settings;
using FinTrack.Shared.Kernel.Time;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Application.Settings;

/// <summary>
/// "Today" in the owner's time zone (ARCHITECTURE 3, 14.1, plan 2 C22): Budget owns the owner's settings, so Accounts asks for them with
/// <see cref="GetOwnerSettings"/> (Budget's Contracts) and never reads Budget's collections. Before the first save the answer is Budget's
/// <c>settings.not_found</c> (404), passed on as it is, so the code is the one Budget answered with before the move.
/// </summary>
public static class OwnerToday
{
    /// <summary>Today for the current owner at <see cref="IClock.UtcNow"/>, or the failure of <see cref="GetOwnerSettings"/>.</summary>
    public static async Task<Result<DateOnly>> ReadAsync(ISender sender, IClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(clock);

        var settings = await sender.Send(new GetOwnerSettings(), cancellationToken).ConfigureAwait(false);
        return settings.IsFailed
            ? settings.ToResult<DateOnly>()
            : Result.Ok(TodayIn(settings.Value.TimeZone, clock.UtcNow));
    }

    /// <summary>The date in <paramref name="timeZone"/> (an IANA ID, as Budget stores it) at <paramref name="utcNow"/>, as Budget's <c>OwnerSettings.Today</c> computes it.</summary>
    public static DateOnly TodayIn(string timeZone, DateTimeOffset utcNow) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, TimeZoneInfo.FindSystemTimeZoneById(timeZone)).DateTime);
}
