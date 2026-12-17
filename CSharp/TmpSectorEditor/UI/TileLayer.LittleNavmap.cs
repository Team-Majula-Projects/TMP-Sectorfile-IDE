using System.Globalization;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class TileLayer
{
    public const string LittleNavmapProvider = "Little Navmap";
    public static string NormalizeLittleNavmapAddress(string address)
    {
        if (!Uri.TryCreate(address.Trim(),UriKind.Absolute,out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new FormatException("Enter a valid HTTP or HTTPS Little Navmap server address.");
        string value = uri.AbsoluteUri.TrimEnd('/');
        if (value.EndsWith("/api/map/image",StringComparison.OrdinalIgnoreCase)) value = value[..^14];
        else if (value.EndsWith("/api",StringComparison.OrdinalIgnoreCase)) value = value[..^4];
        return value + "/";
    }
    // Little Navmap WebAPI /map/image expects a Mercator tile's geographic bounds.
    public static Uri LittleNavmapImageUri(string address,int zoom,int x,int y)
    {
        var topLeft = Coordinates.Geographic(x * 256d,y * 256d,zoom);
        var bottomRight = Coordinates.Geographic((x + 1) * 256d,(y + 1) * 256d,zoom);
        string query = string.Create(CultureInfo.InvariantCulture,$"?leftlon={topLeft.Lon:R}&toplat={topLeft.Lat:R}&rightlon={bottomRight.Lon:R}&bottomlat={bottomRight.Lat:R}&width=256&height=256&format=png&quality=90&detailfactor=10");
        return new Uri(new Uri(NormalizeLittleNavmapAddress(address)),"api/map/image" + query);
    }
}
