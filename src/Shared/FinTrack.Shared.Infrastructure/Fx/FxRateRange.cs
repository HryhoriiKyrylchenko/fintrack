using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Kernel.Monetary;
using MongoDB.Bson.Serialization;

namespace FinTrack.Shared.Infrastructure.Fx;

/// <summary>
/// A recorded range of rate dates against <see cref="Base"/> (always EUR), as stored in
/// <c>ref_fx_rate_ranges</c> (plan 2 C5): every rate the source published from <see cref="From"/> through
/// <see cref="To"/> is stored in <c>ref_fx_rates</c>. A time-series fetch records one after it stored its
/// sets; the coverage rule (<see cref="FxRateCoverage"/>) relies on it to know that no rate was published
/// between a stored set and a later day.
/// </summary>
/// <remarks>
/// Stored shape, mapped by hand: <c>{ _id, schemaVersion, base: "EUR", from: "yyyy-MM-dd", to: "yyyy-MM-dd",
/// recordedAt }</c>. Ranges are only added, never changed; they may overlap.
/// </remarks>
/// <param name="Id">Server-generated version 7 UUID.</param>
/// <param name="SchemaVersion">The stored shape's version.</param>
/// <param name="Base">The base currency; EUR.</param>
/// <param name="From">The first day of the range: the first day of the fetch's answer.</param>
/// <param name="To">The last day: the fetch's last returned day, reaching past it only over the Saturdays and Sundays
/// directly after it; never after the requested end or the day before the fetch was made (UTC).</param>
/// <param name="RecordedAt">When the range was recorded.</param>
public sealed record FxRateRange(
    Guid Id,
    int SchemaVersion,
    Currency Base,
    DateOnly From,
    DateOnly To,
    DateTimeOffset RecordedAt) : IReferenceDocument
{
    /// <summary>The last day of the range; never before <see cref="From"/>.</summary>
    /// <exception cref="ArgumentException">It is before <see cref="From"/>.</exception>
    public DateOnly To { get; } = To >= From ? To : throw new ArgumentException("A range ends on or after its first day.", nameof(To));

    /// <summary>The collection of recorded ranges.</summary>
    public const string CollectionName = "ref_fx_rate_ranges";

    /// <summary>The stored shape's version.</summary>
    public const int CurrentSchemaVersion = 1;

    private static readonly Lock Gate = new();
    private static bool registered;

    /// <inheritdoc />
    public static void RegisterMapping()
    {
        lock (Gate)
        {
            if (registered)
            {
                return;
            }

            BsonClassMap.RegisterClassMap<FxRateRange>(map =>
            {
                map.MapIdMember(range => range.Id);
                map.MapMember(range => range.SchemaVersion).SetElementName("schemaVersion").SetIsRequired(true);
                map.MapMember(range => range.Base).SetElementName("base").SetIsRequired(true);
                map.MapMember(range => range.From).SetElementName("from").SetIsRequired(true);
                map.MapMember(range => range.To).SetElementName("to").SetIsRequired(true);
                map.MapMember(range => range.RecordedAt).SetElementName("recordedAt").SetIsRequired(true);
                map.MapCreator(range => new FxRateRange(range.Id, range.SchemaVersion, range.Base, range.From, range.To, range.RecordedAt));
            });

            registered = true;
        }
    }
}
