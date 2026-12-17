using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TmpSectorEditor.Core;

public sealed class OpenAipAirspaces : IDisposable
{
    public const string Attribution = "Airspace data: openAIP (https://www.openaip.net), CC BY-NC 4.0 (https://creativecommons.org/licenses/by-nc/4.0/).";
    readonly HttpClient client;
    readonly bool ownClient;
    readonly string cacheDirectory;
    public OpenAipAirspaces(HttpClient? client = null, string? cacheDirectory = null)
    {
        ownClient = client == null;
        this.client = client ?? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(45) };
        this.cacheDirectory = cacheDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TmpSectorEditor", "Airspaces");
    }
    public static string[] Countries(string value)
    {
        var countries = value.Split([',', ';', ' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(c => c.ToLowerInvariant()).Distinct().ToArray();
        if (countries.Length == 0 || countries.Length > 5 || countries.Any(c => !Regex.IsMatch(c, "^[a-z]{2}$"))) throw new FormatException("Enter up to five two-letter country codes, for example RU or RU,KZ.");
        return countries;
    }
    public static List<AirspaceArea> Parse(string json)
    {
        using var data = JsonDocument.Parse(json);
        if (data.RootElement.GetProperty("type").GetString() != "FeatureCollection") throw new FormatException("Invalid openAIP airspace export.");
        using var buffer = new MemoryStream(); int count = 0;
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject(); writer.WriteString("type", "FeatureCollection"); writer.WriteStartArray("features");
            foreach (var item in data.RootElement.GetProperty("features").EnumerateArray())
            {
                if (!item.TryGetProperty("properties", out var props) || !props.TryGetProperty("type", out var type) || !type.TryGetInt32(out int code)) continue;
                // openAIP types 1–3 are restricted, danger, and prohibited areas.
                if (code is not (1 or 2 or 3)) continue;
                item.WriteTo(writer); count++;
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return count == 0 ? [] : DangerZoneImport.Read(Encoding.UTF8.GetString(buffer.ToArray()), "openaip.geojson");
    }
    public async Task<(List<AirspaceArea> Zones, DateTime DownloadedUtc)> LoadAsync(string countries, bool refresh, CancellationToken cancellationToken)
    {
        var result = new List<AirspaceArea>(); DateTime timestamp = DateTime.MaxValue;
        foreach (string country in Countries(countries))
        {
            Directory.CreateDirectory(cacheDirectory);
            string path = Path.Combine(cacheDirectory, country + "_asp.geojson");
            List<AirspaceArea> zones;
            if (!refresh && File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromHours(24))
                zones = Parse(await File.ReadAllTextAsync(path, cancellationToken));
            else
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"https://storage.openaip.net/openaip-system-exports/{country}_asp.geojson");
                request.Headers.UserAgent.ParseAdd("TMP-SectorEditor/1.0");
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > 64 * 1024 * 1024) throw new IOException("Airspace download exceeds 64 MB.");
                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken); using var bytes = new MemoryStream();
                byte[] chunk = new byte[81920]; int size;
                while ((size = await stream.ReadAsync(chunk, cancellationToken)) > 0)
                {
                    if (bytes.Length + size > 64 * 1024 * 1024) throw new IOException("Airspace download exceeds 64 MB.");
                    bytes.Write(chunk, 0, size);
                }
                string json = Encoding.UTF8.GetString(bytes.ToArray());
                zones = Parse(json); // Validate the response before replacing the cached export.
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { await File.WriteAllTextAsync(temporary, json, cancellationToken); File.Move(temporary, path, true); }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            result.AddRange(zones);
            timestamp = new[] { timestamp, File.GetLastWriteTimeUtc(path) }.Min();
        }
        return (result.DistinctBy(z => z.Name + "|" + string.Join(';', z.Rings.SelectMany(r => r).Select(p => p.Pair))).ToList(), timestamp);
    }
    public void Dispose() { if (ownClient) client.Dispose(); }
}
