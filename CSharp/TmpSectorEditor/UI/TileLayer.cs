using System.Collections.Concurrent;
using System.Drawing.Imaging;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class TileLayer : IDisposable
{
    public static readonly string[] Providers = ["Google", "Yandex", "Esri"];
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static readonly HttpClient LocalHttp = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
    readonly SemaphoreSlim limit = new(8);
    readonly HttpClient http;
    readonly bool customHttp;
    int generation;
    bool enabled;
    readonly Dictionary<string,string> littleAttributions = [];
    HashSet<string> wanted = [];
    readonly ConcurrentDictionary<string, byte> pending = new();
    readonly Dictionary<string, Bitmap> cache = [];
    readonly Dictionary<string, DateTime> failures = [];
    readonly System.Windows.Forms.Timer retryTimer = new() { Interval = 15000 };
    readonly Control owner;
    readonly CancellationTokenSource cancel = new();
    readonly CancellationToken token;
    bool disposed;
    public string Provider { get; set; } = "Google";
    public bool Enabled { get => enabled; set { enabled = value; if (!value) Volatile.Write(ref wanted,[]); } }
    public string LittleNavmapAddress { get; set; } = "http://localhost:8965/";
    public bool HasVisibleTiles => wanted.Any(cache.ContainsKey);
    public bool HasVisibleFailures => wanted.Any(failures.ContainsKey);
    public float Contrast { get; set; } = 1;
    public event Action? Updated;
    public TileLayer(Control owner, HttpClient? http = null)
    {
        this.owner = owner; this.http = http ?? Http; customHttp = http != null; token=cancel.Token;
        retryTimer.Tick += (_, _) => { if (Enabled && failures.Count > 0) Updated?.Invoke(); };
        retryTimer.Start();
    }
    string Key(int z, int x, int y) => $"{Provider}/{(Provider == LittleNavmapProvider ? LittleNavmapAddress + "/" : "")}{(generation == 0 ? "" : "v" + generation + "/")}{z}/{x}/{y}";
    static string Url(string provider, int z, int x, int y) => provider switch
    {
        "Google" => $"https://mt1.google.com/vt/lyrs=s&x={x}&y={y}&z={z}",
        "Yandex" => $"https://sat01.maps.yandex.net/tiles?l=sat&x={x}&y={y}&z={z}",
        _ => $"https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}?blankTile=false"
    };
    public void Draw(Graphics g, Size size, GeoPoint center, int zoom)
    {
        if (!Enabled) return;
        var (cx, cy) = Coordinates.World(center, zoom, Provider == "Yandex"); double left = cx - size.Width / 2d, top = cy - size.Height / 2d; int tiles = 1 << zoom;
        var visible = new HashSet<string>();
        for (int y = Math.Max(0, (int)Math.Floor(top / 256)); y <= Math.Min(tiles - 1, (int)Math.Floor((top + size.Height) / 256)); y++)
            for (int x = (int)Math.Floor(left / 256); x <= Math.Floor((left + size.Width) / 256); x++)
                visible.Add(Key(zoom, (x % tiles + tiles) % tiles, y));
        Volatile.Write(ref wanted, visible);
        using var attributes = new ImageAttributes();
        float c = Contrast, t = .5f * (1 - c); attributes.SetColorMatrix(new ColorMatrix(new[] { new[] { c, 0f, 0, 0, 0 }, new[] { 0f, c, 0, 0, 0 }, new[] { 0f, 0, c, 0, 0 }, new[] { 0f, 0, 0, 1f, 0 }, new[] { t, t, t, 0, 1f } }));
        for (int y = (int)Math.Floor(top / 256); y <= Math.Floor((top + size.Height) / 256); y++)
        {
            if (y < 0 || y >= tiles) continue;
            for (int x = (int)Math.Floor(left / 256); x <= Math.Floor((left + size.Width) / 256); x++)
            {
                int wrapped = (x % tiles + tiles) % tiles; string key = Key(zoom, wrapped, y); var target = new Rectangle((int)(x * 256 - left), (int)(y * 256 - top), 257, 257);
                if (cache.TryGetValue(key, out var tile)) g.DrawImage(tile, target, 0, 0, tile.Width, tile.Height, GraphicsUnit.Pixel, attributes);
                else
                {
                    for (int parent = zoom - 1; parent >= 0; parent--)
                    {
                        int factor = 1 << (zoom - parent); if (!cache.TryGetValue(Key(parent, wrapped / factor, y / factor), out tile)) continue;
                        float part = 256f / factor; g.DrawImage(tile, target, (wrapped % factor) * part, (y % factor) * part, part, part, GraphicsUnit.Pixel, attributes); break;
                    }
                    if ((!failures.TryGetValue(key, out var retryAfter) || DateTime.UtcNow >= retryAfter) && owner.IsHandleCreated && pending.TryAdd(key, 0)) _ = Fetch(key, Provider, zoom, wrapped, y,LittleNavmapAddress,generation);
                }
            }
        }
        string attribution = Provider switch { "Google" => "© Google", "Yandex" => "© Яндекс", LittleNavmapProvider => littleAttributions.GetValueOrDefault(LittleNavmapAddress,"Little Navmap"), _ => "Esri · Maxar · Earthstar Geographics" };
        using var font = new Font("Segoe UI", 8);
        if (Provider == LittleNavmapProvider)
        { using var format = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter }; g.DrawString(attribution,font,Brushes.White,new RectangleF(6,Math.Max(0,size.Height - 40),Math.Max(1,size.Width - 12),34),format); }
        else { var bounds = g.MeasureString(attribution,font); g.DrawString(attribution,font,Brushes.White,size.Width - bounds.Width - 8,size.Height - bounds.Height - 6); }
    }
    async Task Fetch(string key, string provider, int z, int x, int y,string littleAddress,int requestGeneration)
    {
        Bitmap? image = null; string? attribution = null;
        try
        {
            await limit.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!Volatile.Read(ref wanted).Contains(key)) { pending.TryRemove(key, out _); return; }
                for (int sourceZoom = z; sourceZoom >= 0; sourceZoom--)
                {
                    int factor = 1 << (z - sourceZoom);
                    var url = provider == LittleNavmapProvider ? LittleNavmapImageUri(littleAddress,sourceZoom,x / factor,y / factor).AbsoluteUri : Url(provider, sourceZoom, x / factor, y / factor);
                    using var request = new HttpRequestMessage(HttpMethod.Get,url); request.Headers.UserAgent.ParseAdd("TMP-SectorEditor/2.0");
                    using var response = await (provider == LittleNavmapProvider && !customHttp ? LocalHttp : http).SendAsync(request, token).ConfigureAwait(false);
                    bool missing = response.StatusCode == System.Net.HttpStatusCode.NotFound || response.Headers.TryGetValues("blank-tile", out var flags) && flags.Any(f => f.Equals("true", StringComparison.OrdinalIgnoreCase));
                    if (provider == "Esri" && missing && sourceZoom > 0) continue;
                    response.EnsureSuccessStatusCode();
                    if (provider == LittleNavmapProvider && response.Headers.TryGetValues("Image-Attributions",out var credits))
                        attribution = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(string.Join(" · ",credits),"<[^>]*>",""));
                    if (missing) throw new HttpRequestException("Satellite imagery is unavailable at this location.");
                    byte[] bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
                    using var stream = new MemoryStream(bytes); using var original = Image.FromStream(stream);
                    if (sourceZoom == z) image = new Bitmap(original);
                    else
                    {
                        image = new Bitmap(256, 256);
                        using var graphics = Graphics.FromImage(image);
                        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        using var edges = new ImageAttributes(); edges.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
                        float width = original.Width / (float)factor, height = original.Height / (float)factor;
                        graphics.DrawImage(original, new Rectangle(0, 0, 256, 256), (x % factor) * width, (y % factor) * height, width, height, GraphicsUnit.Pixel, edges);
                    }
                    break;
                }
            }
            finally { limit.Release(); }
            Bitmap? ready = image; image = null;
            if (disposed || owner.IsDisposed || !owner.IsHandleCreated) { ready?.Dispose(); return; }
            owner.BeginInvoke(() =>
            {
                if (disposed) { ready?.Dispose(); return; }
                if (requestGeneration != generation) { ready?.Dispose(); pending.TryRemove(key,out _); return; }
                cache[key] = ready!; pending.TryRemove(key, out _); failures.Remove(key);
                if (provider == LittleNavmapProvider) littleAttributions[littleAddress] = string.IsNullOrWhiteSpace(attribution) ? "Little Navmap" : "Little Navmap · " + attribution;
                while (cache.Count > Math.Max(192, wanted.Count * 2))
                { string old = cache.Keys.FirstOrDefault(k => !wanted.Contains(k)) ?? cache.Keys.First(); cache[old].Dispose(); cache.Remove(old); }
                Updated?.Invoke();
            });
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or ArgumentException or InvalidOperationException or IOException or FormatException)
        {
            image?.Dispose(); pending.TryRemove(key, out _);
            if (!disposed && !owner.IsDisposed && owner.IsHandleCreated) try { owner.BeginInvoke(() => { if (!disposed && requestGeneration == generation) { failures[key] = DateTime.UtcNow.AddSeconds(15); Updated?.Invoke(); } }); } catch (InvalidOperationException) { }
        }
    }
    public void Reload()
    {
        generation++; foreach (var tile in cache.Values) tile.Dispose(); cache.Clear(); failures.Clear(); littleAttributions.Clear(); Volatile.Write(ref wanted,[]); Updated?.Invoke();
    }
    public void Dispose() { if (disposed) return; disposed = true; retryTimer.Dispose(); cancel.Cancel(); foreach (var tile in cache.Values) tile.Dispose(); cache.Clear(); cancel.Dispose(); }
}
