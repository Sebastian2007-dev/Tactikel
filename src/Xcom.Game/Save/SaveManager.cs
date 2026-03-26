using System.Text.Json;

namespace Xcom.Game.Save;

public sealed record SaveEntry(string FilePath, DateTime SavedAt, int Slot);

public sealed class SaveManager
{
    public const int SlotCount       = 3;
    public const int MaxSavesPerSlot = 10;

    private static readonly string SaveRoot =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "XCOM", "Saves");

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    // ── Public API ───────────────────────────────────────────────────────────

    /// <summary>Newest SaveEntry per slot (index 0=slot1 … 2=slot3), null if empty.</summary>
    public SaveEntry?[] GetNewestPerSlot()
    {
        var result = new SaveEntry?[SlotCount];
        for (int i = 0; i < SlotCount; i++)
            result[i] = GetSlotEntries(i + 1).FirstOrDefault();
        return result;
    }

    /// <summary>All entries for a slot (1-based), newest first.</summary>
    public List<SaveEntry> GetSlotEntries(int slot)
    {
        string dir = SlotDir(slot);
        if (!Directory.Exists(dir))
            return [];

        return Directory.EnumerateFiles(dir, "*.json")
            .Select(f =>
            {
                if (TryParseTimestamp(Path.GetFileNameWithoutExtension(f), out var dt))
                    return new SaveEntry(f, dt, slot);
                return null;
            })
            .Where(e => e != null)
            .Cast<SaveEntry>()
            .OrderByDescending(e => e.SavedAt)
            .ToList();
    }

    /// <summary>Saves data to the given slot (1-based). Returns the new SaveEntry.</summary>
    public SaveEntry Save(int slot, GameSaveData data)
    {
        data.SavedAt = DateTime.Now;
        string dir  = SlotDir(slot);
        Directory.CreateDirectory(dir);

        string fileName = data.SavedAt.ToString("yyyy-MM-ddTHH-mm-ss") + ".json";
        string path     = Path.Combine(dir, fileName);
        File.WriteAllText(path, JsonSerializer.Serialize(data, JsonOpts));

        // Prune oldest entries beyond MaxSavesPerSlot
        var entries = GetSlotEntries(slot);
        foreach (var old in entries.Skip(MaxSavesPerSlot))
            File.Delete(old.FilePath);

        return new SaveEntry(path, data.SavedAt, slot);
    }

    /// <summary>Loads and deserializes a SaveEntry.</summary>
    public GameSaveData Load(SaveEntry entry)
    {
        string json = File.ReadAllText(entry.FilePath);
        return JsonSerializer.Deserialize<GameSaveData>(json, JsonOpts)
               ?? throw new InvalidDataException("Corrupt save file: " + entry.FilePath);
    }

    /// <summary>True if any slot has at least one save.</summary>
    public bool HasAnySave() =>
        GetNewestPerSlot().Any(e => e != null);

    // ── Helpers ──────────────────────────────────────────────────────────────

    private string SlotDir(int slot) =>
        Path.Combine(SaveRoot, $"slot{slot}");

    private static bool TryParseTimestamp(string name, out DateTime result)
    {
        // Format: yyyy-MM-ddTHH-mm-ss
        return DateTime.TryParseExact(name, "yyyy-MM-ddTHH-mm-ss",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out result);
    }
}
