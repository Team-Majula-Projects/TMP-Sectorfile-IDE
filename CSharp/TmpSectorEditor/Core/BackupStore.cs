using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TmpSectorEditor.Core;

public static class BackupStore
{
    static string ProgramDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        return directory.Name is "dist" or "dist-pending" && directory.Parent is {} parent && File.Exists(Path.Combine(parent.FullName,"start.bat"))
            ? parent.FullName : directory.FullName;
    }
    static string root = Path.Combine(ProgramDirectory(),"Backups");
    static string prefix = root + Path.DirectorySeparatorChar;
    public static string Root
    {
        get => root;
        set { root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value)); prefix = root + Path.DirectorySeparatorChar; }
    }
    public static bool Contains(string path) => path.Equals(root,StringComparison.OrdinalIgnoreCase) || path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase);
    public static string PreserveFile(string originalPath, byte[] bytes, string kind = "Files")
    {
        originalPath = Path.GetFullPath(originalPath);
        string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(originalPath.ToUpperInvariant())))[..16];
        string name = Path.GetFileName(originalPath); if (name.Length > 80) name = name[..80];
        string directory = Path.Combine(Root,kind,name + "-" + id);
        Directory.CreateDirectory(directory);
        string backup = Path.Combine(directory,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N")[..8] + ".bak");
        WriteBytes(backup,bytes);
        WriteJson(backup + ".json",new { OriginalPath = originalPath, SavedAtUtc = DateTime.UtcNow, Kind = kind });
        return backup;
    }
    public static string PreserveBatch(IEnumerable<KeyValuePair<string,byte[]?>> files)
    {
        string directory = Path.Combine(Root,"AIRAC",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var manifest = new Dictionary<string,string>();
        foreach (var (path,bytes) in files)
        {
            if (bytes == null) continue;
            string name = Path.GetFileName(path); WriteBytes(Path.Combine(directory,name),bytes); manifest[name] = Path.GetFullPath(path);
        }
        WriteJson(Path.Combine(directory,"backup-paths.json"),manifest); return directory;
    }
    internal static void WriteJson<T>(string path, T value) => WriteBytes(path,JsonSerializer.SerializeToUtf8Bytes(value));
    internal static void WriteBytes(string path, byte[] bytes)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { stream.Write(bytes); stream.Flush(true); }
            File.Move(temporary,path,true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
