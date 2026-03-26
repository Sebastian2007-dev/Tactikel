using System.Text.Json;

namespace Xcom.Game.WorldMap;

/// <summary>
/// Parses a Natural Earth 110m GeoJSON file and returns a list of CountryInfo objects.
/// Handles both Polygon and MultiPolygon geometry types.
/// IDs are assigned 1-based in feature order.
/// </summary>
public static class GeoJsonReader
{
    public static List<CountryInfo> Read(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var features = doc.RootElement.GetProperty("features");

        var result = new List<CountryInfo>();
        uint nextId = 1;

        foreach (var feature in features.EnumerateArray())
        {
            var props    = feature.GetProperty("properties");
            var geometry = feature.GetProperty("geometry");
            string geoType = geometry.GetProperty("type").GetString() ?? "";

            string iso    = GetString(props, "ISO_A3");
            string name   = GetString(props, "NAME");
            string nameDe = GetString(props, "NAME_DE");

            var polygons = new List<List<(double Lon, double Lat)>>();

            if (geoType == "Polygon")
            {
                var ring = ReadRing(geometry.GetProperty("coordinates")[0]);
                polygons.Add(ring);
            }
            else if (geoType == "MultiPolygon")
            {
                foreach (var poly in geometry.GetProperty("coordinates").EnumerateArray())
                {
                    // poly[0] = outer ring, poly[1..] = holes (we skip holes)
                    var ring = ReadRing(poly[0]);
                    polygons.Add(ring);
                }
            }

            result.Add(new CountryInfo
            {
                Id       = nextId++,
                Iso      = iso,
                Name     = name,
                NameDe   = nameDe,
                Polygons = polygons,
            });
        }

        return result;
    }

    // ---- Helpers ----

    private static List<(double Lon, double Lat)> ReadRing(JsonElement coords)
    {
        var ring = new List<(double, double)>(coords.GetArrayLength());
        foreach (var pt in coords.EnumerateArray())
        {
            double lon = pt[0].GetDouble();
            double lat = pt[1].GetDouble();
            ring.Add((lon, lat));
        }
        return ring;
    }

    private static string GetString(JsonElement props, string key)
    {
        if (props.TryGetProperty(key, out var el) && el.ValueKind == JsonValueKind.String)
            return el.GetString() ?? "";
        return "";
    }
}
