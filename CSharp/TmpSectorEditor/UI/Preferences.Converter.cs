using System.Text.Json;

namespace TmpSectorEditor;

public sealed partial class Preferences
{
    public string ConverterBackground { get; set; } = "Satellite";
    public string ConverterSatelliteProvider { get; set; } = "Google";
    public string LittleNavmapAddress { get; set; } = "http://localhost:8965/";
    void LoadConverter(JsonElement settings)
    {
        if (settings.TryGetProperty("converterBackground",out var background) && background.ValueKind == JsonValueKind.String && background.GetString() is "Satellite" or "Little Navmap") ConverterBackground = background.GetString()!;
        if (settings.TryGetProperty("converterSatelliteProvider",out var satellite) && satellite.ValueKind == JsonValueKind.String && TileLayer.Providers.Contains(satellite.GetString())) ConverterSatelliteProvider = satellite.GetString()!;
        if (settings.TryGetProperty("littleNavmapAddress",out var address) && address.ValueKind == JsonValueKind.String)
            try { LittleNavmapAddress = TileLayer.NormalizeLittleNavmapAddress(address.GetString()!); } catch (FormatException) { }
    }
}
