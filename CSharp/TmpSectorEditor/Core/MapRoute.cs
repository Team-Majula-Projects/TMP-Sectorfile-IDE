namespace TmpSectorEditor.Core;

public sealed record MapRoute(string Key,string Name,string Category,string Airport = "",string Runways = "",string Group = "",GeoPoint? LabelPosition = null,int Type = 0)
{
    public static bool IsAirway(string role) => role is ".awy" or ".awh" or ".awl" or ".hairway" or ".lairway";
}
