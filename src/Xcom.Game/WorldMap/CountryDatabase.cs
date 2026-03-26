using System.Text.Json;

namespace Xcom.Game.WorldMap;

/// <summary>
/// Loads country_data.json, merges with GeoJSON data, and provides fast lookups by ID or ISO.
/// </summary>
public sealed class CountryDatabase
{
    /// <summary>All countries keyed by their uint picking ID (1-based).</summary>
    public IReadOnlyDictionary<uint, CountryInfo> ById    => _byId;

    /// <summary>All countries keyed by ISO_A3.</summary>
    public IReadOnlyDictionary<string, CountryInfo> ByIso => _byIso;

    /// <summary>All cluster definitions keyed by cluster ID string.</summary>
    public IReadOnlyDictionary<string, ClusterInfo> Clusters => _clusters;

    /// <summary>Flat ordered list of all countries (GeoJSON order, 1-indexed).</summary>
    public IReadOnlyList<CountryInfo> All => _all;

    private readonly Dictionary<uint, CountryInfo>   _byId    = [];
    private readonly Dictionary<string, CountryInfo> _byIso   = [];
    private readonly Dictionary<string, ClusterInfo> _clusters = [];
    private readonly List<CountryInfo>               _all     = [];

    // ---- Factory ----

    /// <summary>
    /// Reads GeoJSON and country_data.json, returns a fully merged CountryDatabase.
    /// </summary>
    public static CountryDatabase Load(string geoJsonPath, string countryDataPath)
    {
        var db = new CountryDatabase();

        // 1. Parse GeoJSON → base country list
        var countries = GeoJsonReader.Read(geoJsonPath);
        foreach (var c in countries)
        {
            db._all.Add(c);
            db._byId[c.Id]   = c;
            if (!string.IsNullOrEmpty(c.Iso))
                db._byIso[c.Iso] = c;
        }

        // 2. Load country_data.json if it exists
        if (!File.Exists(countryDataPath))
            return db;

        using var doc   = JsonDocument.Parse(File.ReadAllText(countryDataPath));
        var root        = doc.RootElement;

        // 2a. Parse cluster definitions
        if (root.TryGetProperty("clusters", out var clustersEl))
        {
            foreach (var cl in clustersEl.EnumerateArray())
            {
                string id   = GetStr(cl, "id");
                string disp = GetStr(cl, "displayName");
                string desc = GetStr(cl, "description");
                if (string.IsNullOrEmpty(id)) continue;
                db._clusters[id] = new ClusterInfo
                {
                    Id          = id,
                    DisplayName = disp,
                    Description = desc,
                };
            }
        }

        // 2b. Merge per-country data
        if (root.TryGetProperty("countries", out var countriesEl))
        {
            foreach (var entry in countriesEl.EnumerateArray())
            {
                string iso = GetStr(entry, "iso");
                if (string.IsNullOrEmpty(iso)) continue;
                if (!db._byIso.TryGetValue(iso, out var info)) continue;

                // Override display name if provided
                string dispName = GetStr(entry, "displayName");
                // CountryInfo is sealed with init props; we can only override via ClusterId and Properties
                // (displayName override is handled via Properties dict convention)
                if (!string.IsNullOrEmpty(dispName))
                    info.Properties["_displayName"] = dispName;

                // Cluster assignment
                string? cluster = null;
                if (entry.TryGetProperty("cluster", out var clEl) && clEl.ValueKind == JsonValueKind.String)
                    cluster = clEl.GetString();
                info.ClusterId = cluster;

                // Extra properties
                if (entry.TryGetProperty("properties", out var propsEl) && propsEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in propsEl.EnumerateObject())
                    {
                        string val = prop.Value.ValueKind == JsonValueKind.String
                            ? prop.Value.GetString() ?? ""
                            : prop.Value.ToString();
                        info.Properties[prop.Name] = val;
                    }
                }
            }
        }

        // 2c. Populate cluster member lists
        foreach (var c in db._all)
        {
            if (c.ClusterId is not null && db._clusters.TryGetValue(c.ClusterId, out var cl))
                cl.Members.Add(c);
        }

        return db;
    }

    // ---- Helpers ----

    private static string GetStr(JsonElement el, string key)
    {
        if (el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
            return v.GetString() ?? "";
        return "";
    }

    /// <summary>
    /// Returns the best display name for a country, considering _displayName override in Properties.
    /// </summary>
    public string GetDisplayName(CountryInfo c)
    {
        if (c.Properties.TryGetValue("_displayName", out var ov) && !string.IsNullOrEmpty(ov))
            return ov;
        return c.DisplayName;
    }
}
