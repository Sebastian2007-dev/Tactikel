namespace Xcom.Game.WorldMap;

/// <summary>
/// Represents a single country (or cluster) on the globe.
/// Id 0 is reserved for "ocean / no country".
/// </summary>
public sealed class CountryInfo
{
    /// <summary>1-based unique ID, used as key in the CPU picking array.</summary>
    public uint Id { get; init; }

    /// <summary>ISO 3166-1 alpha-3 code, e.g. "DEU".</summary>
    public string Iso { get; init; } = "";

    /// <summary>English name from GeoJSON (NAME property).</summary>
    public string Name { get; init; } = "";

    /// <summary>German name from GeoJSON (NAME_DE property). May be empty.</summary>
    public string NameDe { get; init; } = "";

    /// <summary>
    /// Optional cluster ID (matches ClusterInfo.Id in CountryDatabase).
    /// When set, this country is treated as part of a cluster for picking/display.
    /// </summary>
    public string? ClusterId { get; set; }

    /// <summary>
    /// All polygons of this country.  Each polygon is a list of (lon, lat) pairs.
    /// For MultiPolygon features this list has more than one entry.
    /// </summary>
    public List<List<(double Lon, double Lat)>> Polygons { get; init; } = [];

    /// <summary>Custom key/value metadata loaded from country_data.json.</summary>
    public Dictionary<string, string> Properties { get; init; } = [];

    /// <summary>Display name: German if available, otherwise English.</summary>
    public string DisplayName => !string.IsNullOrEmpty(NameDe) ? NameDe : Name;
}

/// <summary>Represents a named cluster of small countries shown as a single entity.</summary>
public sealed class ClusterInfo
{
    /// <summary>Cluster identifier, referenced by CountryInfo.ClusterId.</summary>
    public string Id { get; init; } = "";

    public string DisplayName { get; init; } = "";
    public string Description  { get; init; } = "";

    /// <summary>All member countries (populated by CountryDatabase after loading).</summary>
    public List<CountryInfo> Members { get; } = [];
}
