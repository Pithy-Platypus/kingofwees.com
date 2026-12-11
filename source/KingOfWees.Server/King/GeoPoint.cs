using System.Text.Json.Serialization;

namespace KingOfWees.Server.King;

// Location privacy: every way of setting a coordinate (constructor, `with`, JSON, Mongo reads, configuration) rounds
// it to 3 decimals (~110 m, about a block), so no finer coordinate can reach storage. Why → docs/patterns/location-privacy.md.
public sealed record GeoPoint
{
    public const int Decimals = 3;
    private const double Scale = 1000; // 10^Decimals

    public GeoPoint(double latitude, double longitude)
    {
        Latitude = latitude;
        Longitude = longitude;
    }

    // Required: JSON would otherwise read a missing coordinate as 0 — a real place, off the coast of Africa.
    [JsonRequired]
    public double Latitude { get; init => field = Round(value); }

    [JsonRequired]
    public double Longitude { get; init => field = Round(value); }

    // The browser's roundToBlock, operation for operation: scale, round away from zero, divide. Not Math.Round(value, 3):
    // from .NET 11 it rounds the double's exact value, so 45.5235 (stored a hair under the midpoint) gives 45.523 where
    // the browser gives 45.524.
    private static double Round(double coordinate) => Math.Round(coordinate * Scale, MidpointRounding.AwayFromZero) / Scale;
}
