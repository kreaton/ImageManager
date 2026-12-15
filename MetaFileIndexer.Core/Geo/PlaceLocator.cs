namespace MetaFileIndexer.Core.Geo;

/// <summary>The place stored for a GPS position.</summary>
public sealed record PlaceInfo(int PlaceId, string Place, string Feature, string Region, string CountryCode, string Country, double DistanceKm);

/// <summary>Turns a GPS position into a place. Must be safe to call from several threads.</summary>
public interface IPlaceLocator
{
    /// <summary>Names the index the places come from, stored with each location so a rebuilt index can redo them.</summary>
    string Stamp { get; }

    PlaceInfo? Locate(double latitude, double longitude);
}

/// <summary>The nearest place in a <see cref="GeoIndex"/>; by default the nearest populated place (town, village, farm village).</summary>
public sealed class PlaceLocator(GeoIndex index, bool populatedOnly = true) : IPlaceLocator
{
    public GeoIndex Index { get; } = index;

    public string Stamp { get; } = index.Stamp + (populatedOnly ? "" : " (any feature)");

    public PlaceInfo? Locate(double latitude, double longitude)
    {
        if (Index.Places.Count == 0)
            return null;
        // The k-d tree records how many nodes a search visited, so searches don't share it.
        List<ReverseResult> hits;
        lock (Index)
            hits = Index.ReverseLookup(latitude, longitude, 1, populatedOnly);
        if (hits.FirstOrDefault() is not { } hit)
            return null;
        var p = hit.Place;
        return new PlaceInfo(p.Id, p.Name, p.FeatureDescription, p.Region, p.CountryCode, p.Country, Math.Round(hit.DistanceKm, 3));
    }
}
