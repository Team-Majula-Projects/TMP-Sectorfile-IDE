using System.Text.Json;

namespace TmpSectorEditor;

public sealed partial class Preferences
{
    const int RecentSectorLimit = 12;
    public List<string> RecentSectors { get; } = [];

    static string? NormalizeSectorPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return System.IO.Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }
    void LoadRecentSectors(JsonElement settings)
    {
        if (!settings.TryGetProperty("recentSectors", out var recent) || recent.ValueKind != JsonValueKind.Array) return;
        foreach (var entry in recent.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String || NormalizeSectorPath(entry.GetString()) is not {} path || RecentSectors.Contains(path, StringComparer.OrdinalIgnoreCase)) continue;
            RecentSectors.Add(path); if (RecentSectors.Count == RecentSectorLimit) break;
        }
    }
    public void RememberSector(string path)
    {
        if (NormalizeSectorPath(path) is not {} normalized) return;
        if (RecentSectors.Count > 0 && RecentSectors[0].Equals(normalized, StringComparison.OrdinalIgnoreCase)) return;
        RecentSectors.RemoveAll(p => p.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        RecentSectors.Insert(0, normalized);
        if (RecentSectors.Count > RecentSectorLimit) RecentSectors.RemoveRange(RecentSectorLimit, RecentSectors.Count - RecentSectorLimit);
        Save();
    }
}
