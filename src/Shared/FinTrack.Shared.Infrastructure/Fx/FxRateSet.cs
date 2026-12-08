using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Kernel.Monetary;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;

namespace FinTrack.Shared.Infrastructure.Fx;

/// <summary>
/// The rates published for one rate date, against <see cref="Base"/> (always EUR), as stored in
/// <c>ref_fx_rates</c> (plan 1a D8): one document per base and rate date, unique by index.
/// </summary>
/// <remarks>
/// Stored shape, mapped by hand: <c>{ _id, schemaVersion, base: "EUR", date: "yyyy-MM-dd",
/// rates: { PLN: Decimal128, USD: Decimal128 }, fetchedAt }</c>. <c>date</c> sorts as a string in
/// date order. Rates are kept as published (units per EUR), not rounded.
/// <para>
/// Two paths store sets in the same shape. A current-rate fetch upserts the one set of its rate date
/// (rates and <c>fetchedAt</c> replaced). A time-series fetch (plan 2 C5) inserts sets of dates not stored
/// yet, all with the fetch time, and never changes the rates of a stored set (a past set is final); of a
/// stored set it refreshes only <c>fetchedAt</c>, and only for the newest day it returned.
/// </para>
/// <para>
/// So <c>fetchedAt</c> is when the source last returned this date on the current-rate path or as the newest
/// day of a time-series answer, or, for an older day first stored by a time-series fetch, when that fetch was
/// made. The current rule reads it only on the set with the newest rate date ("fetched today"), never to find
/// the most recently fetched set, because a time-series fetch stores old dates with a recent <c>fetchedAt</c>.
/// </para>
/// </remarks>
/// <param name="Id">Server-generated version 7 UUID.</param>
/// <param name="SchemaVersion">The stored shape's version.</param>
/// <param name="Base">The base currency; EUR.</param>
/// <param name="Date">The rate date.</param>
/// <param name="Rates">Units of each currency (by code) per unit of <paramref name="Base"/>; every rate above zero.</param>
/// <param name="FetchedAt">When the source last returned this rate date as its latest (current-rate path or the newest day of a time series), or when a time-series fetch first stored it.</param>
public sealed record FxRateSet(
    Guid Id,
    int SchemaVersion,
    Currency Base,
    DateOnly Date,
    IReadOnlyDictionary<string, decimal> Rates,
    DateTimeOffset FetchedAt) : IReferenceDocument
{
    /// <summary>The collection of stored rate sets.</summary>
    public const string CollectionName = "ref_fx_rates";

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

            BsonClassMap.RegisterClassMap<FxRateSet>(map =>
            {
                map.MapIdMember(set => set.Id);
                map.MapMember(set => set.SchemaVersion).SetElementName("schemaVersion").SetIsRequired(true);
                map.MapMember(set => set.Base).SetElementName("base").SetIsRequired(true);
                map.MapMember(set => set.Date).SetElementName("date").SetIsRequired(true);
                map.MapMember(set => set.Rates).SetElementName("rates").SetIsRequired(true).SetSerializer(new RatesSerializer());
                map.MapMember(set => set.FetchedAt).SetElementName("fetchedAt").SetIsRequired(true);
                map.MapCreator(set => new FxRateSet(set.Id, set.SchemaVersion, set.Base, set.Date, set.Rates, set.FetchedAt));
            });

            registered = true;
        }
    }

    /// <summary>The rates as a document of currency code to <c>Decimal128</c>, read strictly by the shared decimal format.</summary>
    private sealed class RatesSerializer : SerializerBase<IReadOnlyDictionary<string, decimal>>
    {
        public override IReadOnlyDictionary<string, decimal> Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
        {
            var decimals = BsonSerializer.LookupSerializer<decimal>();
            var rates = new Dictionary<string, decimal>(StringComparer.Ordinal);

            context.Reader.ReadStartDocument();
            while (context.Reader.ReadBsonType() != BsonType.EndOfDocument)
            {
                var code = context.Reader.ReadName();
                rates.Add(code, decimals.Deserialize(context));
            }

            context.Reader.ReadEndDocument();
            return rates;
        }

        public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, IReadOnlyDictionary<string, decimal> value)
        {
            ArgumentNullException.ThrowIfNull(value);
            var decimals = BsonSerializer.LookupSerializer<decimal>();

            context.Writer.WriteStartDocument();
            foreach (var (code, rate) in value.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                context.Writer.WriteName(code);
                decimals.Serialize(context, rate);
            }

            context.Writer.WriteEndDocument();
        }
    }
}
