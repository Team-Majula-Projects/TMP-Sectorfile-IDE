using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace TmpSectorEditor.Core;

public sealed record AiracDatabase(string Path,string Version,int SchemaVersion,string Sha256);
public sealed record AiracServerMetadata(string Version,int SchemaVersion,long Bytes,string Sha256,string DownloadUrl);
public sealed class AiracClient : IDisposable
{
    public const string DefaultServer = "http://levlvovichapi.ru:2327";
    readonly HttpClient client;
    readonly bool ownClient;
    readonly string cache;
    public AiracClient(HttpClient? client=null,string? cache=null)
    {
        ownClient=client==null; this.client=client??new HttpClient { Timeout=TimeSpan.FromMinutes(3) };
        this.cache=cache??System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TmpSectorEditor","AiracCache");
    }
    public static void Validate(string path,string version)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false }.ToString()); db.Open();
        using var cmd=db.CreateCommand(); cmd.CommandText="PRAGMA quick_check"; if(cmd.ExecuteScalar()?.ToString()!="ok") throw new FormatException("AIRAC SQLite integrity check failed.");
        cmd.CommandText="PRAGMA user_version"; if(System.Convert.ToInt32(cmd.ExecuteScalar())!=2) throw new FormatException("AIRAC server must provide SQLite schema 2.");
        cmd.CommandText="SELECT value FROM metadata WHERE key='version'"; if(cmd.ExecuteScalar()?.ToString()!=version) throw new FormatException("AIRAC version and database do not match.");
        foreach(string table in new[]{"airports","fixes","navaids","runways","airways","gates"}) { cmd.CommandText=$"SELECT * FROM {table} LIMIT 0"; using var reader=cmd.ExecuteReader(); }
    }
    public async Task<AiracDatabase> LoadAsync(string server,IProgress<string>? progress,CancellationToken token)
    {
        if(!Uri.TryCreate(server.TrimEnd('/')+"/",UriKind.Absolute,out var root) || root.Scheme is not "http" and not "https" || !string.IsNullOrEmpty(root.UserInfo)) throw new FormatException("Enter an HTTP or HTTPS AIRAC server address.");
        Directory.CreateDirectory(cache);
        for(int attempt=0;attempt<2;attempt++)
        {
            progress?.Report("Checking AIRAC server…");
            using var response=await client.GetAsync(new Uri(root,"api/airac"),token).ConfigureAwait(false);
            if((int)response.StatusCode==503) throw new FormatException("AIRAC server is preparing its database. Retry shortly.");
            response.EnsureSuccessStatusCode();
            var meta=JsonSerializer.Deserialize<AiracServerMetadata>(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false),new JsonSerializerOptions { PropertyNameCaseInsensitive=true })??throw new FormatException("Invalid AIRAC server metadata.");
            string version=meta.Version??"",digest=meta.Sha256??"",downloadUrl=meta.DownloadUrl??"";
            if(meta.SchemaVersion!=2 || !Regex.IsMatch(version,@"^\d{6}$") || !Regex.IsMatch(digest,@"^[a-fA-F0-9]{64}$") || string.IsNullOrWhiteSpace(downloadUrl) || meta.Bytes is <=0 or >536870912) throw new FormatException("AIRAC server must provide SQLite schema 2.");
            string path=System.IO.Path.Combine(cache,digest.ToUpperInvariant()+".sqlite");
            if(File.Exists(path))
            {
                using var existing=File.OpenRead(path);
                if(System.Convert.ToHexString(await SHA256.HashDataAsync(existing,token).ConfigureAwait(false)).Equals(digest,StringComparison.OrdinalIgnoreCase)) { Validate(path,version); return new(path,version,meta.SchemaVersion,digest); }
            }
            var uri=new Uri(root,downloadUrl);
            if(uri.Scheme!=root.Scheme || uri.Host!=root.Host || uri.Port!=root.Port) throw new FormatException("AIRAC download must use the selected server.");
            string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                progress?.Report("Downloading AIRAC SQLite…");
                using var request=new HttpRequestMessage(HttpMethod.Get,uri);
                using var data=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false); data.EnsureSuccessStatusCode();
                if(data.Content.Headers.ContentLength>536870912) throw new FormatException("AIRAC download is too large.");
                using var input=await data.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256); long size=0; var timer=System.Diagnostics.Stopwatch.StartNew();
                await using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
                {
                    byte[] buffer=new byte[81920]; int count;
                    while((count=await input.ReadAsync(buffer,token).ConfigureAwait(false))>0)
                    {
                        size+=count; if(size>536870912) throw new FormatException("AIRAC download is too large.");
                        await output.WriteAsync(buffer.AsMemory(0,count),token).ConfigureAwait(false); hash.AppendData(buffer,0,count);
                        if(timer.ElapsedMilliseconds>200) { progress?.Report($"AIRAC: {size*100/Math.Max(1,meta.Bytes)}%"); timer.Restart(); }
                    }
                }
                if(size!=meta.Bytes || !System.Convert.ToHexString(hash.GetHashAndReset()).Equals(digest,StringComparison.OrdinalIgnoreCase))
                { if(attempt==0) continue; throw new FormatException("AIRAC checksum mismatch. Retry the download."); }
                Validate(temporary,version); File.Move(temporary,path,true); return new(path,version,meta.SchemaVersion,digest);
            }
            finally { if(File.Exists(temporary)) File.Delete(temporary); }
        }
        throw new FormatException("AIRAC checksum mismatch. Retry the download.");
    }
    public void Dispose() { if(ownClient) client.Dispose(); }
}
