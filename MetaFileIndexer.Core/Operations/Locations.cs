using MetaFileIndexer.Core.Geo;

namespace MetaFileIndexer.Core;

/// <summary>Fills in the places of the GPS positions in a database from a GeoNames index.</summary>
public static class Locations
{
    /// <summary>How many positions there are, and how many have no place from this locator yet.</summary>
    public static (long Positions, long ToLocate) Count(string databasePath, string? stamp)
    {
        using var connection = Schema.OpenReadOnly(databasePath);
        var positions = Convert.ToInt64(Schema.Scalar(connection, "SELECT COUNT(*) FROM locations"));
        var toLocate = Convert.ToInt64(Schema.Scalar(connection, "SELECT COUNT(*) FROM locations WHERE located_with IS NOT @stamp", ("@stamp", stamp)));
        return (positions, toLocate);
    }

    /// <summary>
    /// Gives every position the nearest place from <paramref name="locator"/>: all of them, or only those not
    /// located with this index yet (new ones, and those located with an index since rebuilt). Returns how many got a place.
    /// </summary>
    public static int Locate(string databasePath, IPlaceLocator locator, bool all = false,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        using var connection = Schema.Open(databasePath);
        var todo = new List<(long Id, double Lat, double Lon)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = all
                ? "SELECT file_id, latitude, longitude FROM locations"
                : "SELECT file_id, latitude, longitude FROM locations WHERE located_with IS NOT @stamp";
            command.Parameters.AddWithValue("@stamp", locator.Stamp);
            using var r = command.ExecuteReader();
            while (r.Read())
                todo.Add((r.GetInt64(0), r.GetDouble(1), r.GetDouble(2)));
        }

        using var update = connection.CreateCommand();
        update.CommandText = """
            UPDATE locations SET place_id = @placeId, place = @place, feature = @feature, region = @region, country_code = @cc,
                                 country = @country, distance_km = @distance, located_with = @with
            WHERE file_id = @id
            """;
        foreach (var name in new[] { "@placeId", "@place", "@feature", "@region", "@cc", "@country", "@distance", "@with", "@id" })
            update.Parameters.AddWithValue(name, DBNull.Value);

        var located = 0;
        var transaction = connection.BeginTransaction();
        try
        {
            for (var i = 0; i < todo.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (id, lat, lon) = todo[i];
                var place = locator.Locate(lat, lon);
                var p = update.Parameters;
                p["@placeId"].Value = (object?)place?.PlaceId ?? DBNull.Value;
                p["@place"].Value = (object?)place?.Place ?? DBNull.Value;
                p["@feature"].Value = (object?)place?.Feature ?? DBNull.Value;
                p["@region"].Value = (object?)place?.Region ?? DBNull.Value;
                p["@cc"].Value = (object?)place?.CountryCode ?? DBNull.Value;
                p["@country"].Value = (object?)place?.Country ?? DBNull.Value;
                p["@distance"].Value = (object?)place?.DistanceKm ?? DBNull.Value;
                p["@with"].Value = locator.Stamp;
                p["@id"].Value = id;
                update.Transaction = transaction;
                update.ExecuteNonQuery();
                if (place is not null)
                    located++;
                if (i % 1000 == 999)
                {
                    transaction.Commit();
                    transaction.Dispose();
                    transaction = connection.BeginTransaction();
                    progress?.Report(new OperationProgress(i + 1, todo.Count, null));
                }
            }
        }
        finally
        {
            transaction.Commit();
            transaction.Dispose();
        }
        progress?.Report(new OperationProgress(todo.Count, todo.Count, null));
        return located;
    }
}
