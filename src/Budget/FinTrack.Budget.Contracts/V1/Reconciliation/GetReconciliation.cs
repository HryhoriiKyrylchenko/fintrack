using FluentResults;
using Mediator;

namespace FinTrack.Budget.Contracts.V1.Reconciliation;

/// <summary>
/// Compares, per currency, what the owner's savings buckets hold with what their accounts hold on one day, as a total and for each group of
/// linked buckets and accounts, and proposes the adjustments that would make them agree (ARCHITECTURE 4.8, plan 2 C4 and C24). Read only:
/// nothing is written; the owner confirms a proposal by sending
/// <c>AddAdjustment</c>. <c>GET /api/v1/reconciliation[?asOf=yyyy-MM-dd]</c>.
/// </summary>
/// <remarks>
/// <para>
/// The state on <paramref name="AsOf"/> is "as known today": it counts the entries dated on or before that day, and every reversal
/// whatever its own date, so an entry reversed later counts as if it never happened.
/// </para>
/// <para>
/// Fails with <c>NotFound</c> <c>settings.not_found</c> before the owner's settings are saved (today is needed), and with
/// <c>BusinessRule</c> <c>entry.date_in_future</c> (422) when <paramref name="AsOf"/> is after today in the owner's time zone; it is
/// never clamped. A day before the first entry is an ordinary answer.
/// </para>
/// </remarks>
/// <param name="AsOf">
/// The day to compare on (<c>yyyy-MM-dd</c>), not after today in the owner's time zone; <c>null</c> means today in the owner's time zone.
/// </param>
public sealed record GetReconciliation(DateOnly? AsOf = null) : IQuery<Result<IReadOnlyList<ReconciliationDto>>>;
