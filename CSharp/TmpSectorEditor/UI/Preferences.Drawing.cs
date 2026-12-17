using System.Text.Json;

namespace TmpSectorEditor;

public sealed partial class Preferences
{
    public bool ManualFigures { get; set; }
    public bool ManualFigureTfl { get; set; } = true;
    public int FigureDashCount { get; set; } = 24;
    void LoadDrawing(JsonElement settings)
    {
        if (settings.TryGetProperty("manualFigures",out var manual) && manual.ValueKind is JsonValueKind.True or JsonValueKind.False) ManualFigures = manual.GetBoolean();
        if (settings.TryGetProperty("manualFigureTfl",out var tfl) && tfl.ValueKind is JsonValueKind.True or JsonValueKind.False) ManualFigureTfl = tfl.GetBoolean();
        if (settings.TryGetProperty("figureDashCount",out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out int value) && value is >= 1 and <= 1000) FigureDashCount = value;
    }
}
