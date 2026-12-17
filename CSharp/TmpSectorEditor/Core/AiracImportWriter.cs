using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TmpSectorEditor.Core;

public sealed record AiracManagedFile(string Category,string Name,string Section,string BlockHash,int Count);
public sealed record AiracImportManifest(int Format,string Version,string DatabaseHash,string Fir,List<AiracManagedFile> Files);
public sealed record AiracWrittenImport(string Directory,List<string> Files,string IncludeFile);
public sealed record AiracFileType(string Category,string Caption,IReadOnlyList<string> Extensions);

public static class AiracImportWriter
{
    public const string ManifestName="airac-import.json";
    public static IReadOnlyList<AiracFileType> FileTypes { get; } = Array.AsReadOnly(new AiracFileType[]
    {
        new("fixes","FIX points",[".fix"]),
        new("vor","VOR",[".vor"]),
        new("ndb","NDB",[".ndb"]),
        new("airports","Airports",[".ap",".apt"]),
        new("runways","Runways",[".rw",".rwy"]),
        new("gates","Gates",[".gts"]),
        new("airways","Airways",[".awy"]),
        new("airways_high","Upper airways",[".awh"]),
        new("airways_low","Lower airways",[".awl"])
    });
    public static AiracFileType? FileType(string? path)
    {
        string extension=Formats.Ext(path);
        return FileTypes.FirstOrDefault(type=>type.Extensions.Contains(extension,StringComparer.OrdinalIgnoreCase));
    }
    public static string ReplacementCategory(string path) => FileType(path)?.Category
        ?? throw new FormatException("Choose a FIX, VOR, NDB, APT/AP, RW/RWY, GTS, AWY, AWH or AWL file to replace.");
    public static AiracImportPlan PrepareReplacement(AiracImportPlan plan,string path)
    {
        path=Path.GetFullPath(path);
        string category=ReplacementCategory(path);
        if(!File.Exists(path)) throw new IOException("Select an existing file to replace.");
        var file=plan.Files.SingleOrDefault(f=>f.Category==category)??throw new FormatException("The selected file category was not generated.");
        return plan with { Files=[file],ReplacementPath=path,ReplacementHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) };
    }
    public static void ReplaceFile(AiracImportPlan plan,string target)
    {
        target=Path.GetFullPath(target);
        if(plan.Files.Count!=1||plan.Files[0].Category!=ReplacementCategory(target)||plan.ReplacementHash==null||
            !string.Equals(plan.ReplacementPath,target,StringComparison.OrdinalIgnoreCase)) throw new FormatException("Preview the replacement file before importing.");
        byte[] original=File.ReadAllBytes(target);
        if(Convert.ToHexString(SHA256.HashData(original))!=plan.ReplacementHash) throw new IOException("The replacement file changed after preview. Refresh the preview.");
        string temporary=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temporary,plan.Files[0].Content,new UTF8Encoding(false));
            if(!File.ReadAllBytes(target).SequenceEqual(original)) throw new IOException("The replacement file changed after preview. Refresh the preview.");
            File.Move(temporary,target,true);
        }
        finally { if(File.Exists(temporary)) File.Delete(temporary); }
    }
    static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.Replace("\r\n","\n"))));
    public static AiracImportManifest? ReadManifest(string directory)
    {
        string path=Path.Combine(directory,ManifestName);
        return File.Exists(path)?JsonSerializer.Deserialize<AiracImportManifest>(File.ReadAllText(path)):null;
    }
    static (int Start,int Length,string Text) Block(string text,string category)
    {
        string start=AiracImport.Begin(category),end=AiracImport.End(category);
        int a=text.IndexOf(start,StringComparison.Ordinal),b=a<0?-1:text.IndexOf(end,a+start.Length,StringComparison.Ordinal);
        if(a<0||b<0||text.IndexOf(start,a+start.Length,StringComparison.Ordinal)>=0) throw new IOException("AIRAC import block is missing or duplicated. Choose a new output folder.");
        b+=end.Length; if(b<text.Length&&text[b]=='\r') b++; if(b<text.Length&&text[b]=='\n') b++;
        return(a,b-a,text[a..b]);
    }
    public static AiracWrittenImport Write(AiracImportPlan plan,string directory,bool update)
    {
        directory=Path.GetFullPath(directory);
        if(plan.Files.Count==0) throw new FormatException("Select at least one AIRAC category.");
        AiracImportManifest? previous=ReadManifest(directory);
        if(update && (previous==null||previous.Format!=1)) throw new IOException("Select a folder previously created by AIRAC import.");
        if(update && previous!.Fir!=plan.Fir) throw new IOException("This import folder belongs to a different FIR.");
        if(!update && Directory.Exists(directory)) throw new IOException("Choose a new output folder that does not exist yet.");
        var replacements=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        var expected=new Dictionary<string,byte[]?>(StringComparer.OrdinalIgnoreCase);
        var managed=previous?.Files.ToDictionary(f=>f.Category)??new Dictionary<string,AiracManagedFile>();
        var retired=new List<string>();
        if(previous!=null&&plan.Files.Any(f=>f.Category.StartsWith("airways")))
        {
            foreach(var old in previous.Files.Where(f=>f.Category.StartsWith("airways")&&!plan.Files.Any(n=>n.Category==f.Category&&n.Name==f.Name)))
            {
                string path=Path.Combine(directory,old.Name);
                if(File.Exists(path))
                {
                    expected[path]=File.ReadAllBytes(path); string original=Document.ReadText(path); var block=Block(original,old.Category);
                    if(Hash(block.Text)!=old.BlockHash) throw new IOException("An imported AIRAC block was edited manually. Move those edits outside the block or create a new output folder.");
                    replacements[path]=new UTF8Encoding(false).GetBytes(original.Remove(block.Start,block.Length)); retired.Add(path);
                }
                managed.Remove(old.Category);
            }
        }
        foreach(var file in plan.Files)
        {
            string path=Path.Combine(directory,file.Name); string text=file.Content;
            expected[path]=File.Exists(path)?File.ReadAllBytes(path):null;
            if(expected[path]!=null)
            {
                if(!managed.TryGetValue(file.Category,out var old)||old.Name!=file.Name) throw new IOException("An output file already exists and is not managed by this import.");
                string original=Document.ReadText(path); var block=Block(original,file.Category);
                if(Hash(block.Text)!=old.BlockHash) throw new IOException("An imported AIRAC block was edited manually. Move those edits outside the block or create a new output folder.");
                text=original.Remove(block.Start,block.Length).Insert(block.Start,file.Content);
            }
            replacements[path]=new UTF8Encoding(false).GetBytes(text);
            managed[file.Category]=new(file.Category,file.Name,file.Section,Hash(file.Content),file.Count);
        }
        string manifest=Path.Combine(directory,ManifestName); expected[manifest]=File.Exists(manifest)?File.ReadAllBytes(manifest):null;
        replacements[manifest]=JsonSerializer.SerializeToUtf8Bytes(new AiracImportManifest(1,plan.Version,plan.Hash,plan.Fir,managed.Values.OrderBy(f=>f.Category).ToList()),new JsonSerializerOptions { WriteIndented=true });
        string include=Path.Combine(directory,"airac-include.isc"); expected[include]=File.Exists(include)?File.ReadAllBytes(include):null;
        // The include is a managed, standalone fragment; never overwrite edits to it.
        if(expected[include]!=null && previous!=null)
        {
            string content=Document.ReadText(include),legacy="// AIRAC import include fragment\n"+string.Concat(previous.Files.OrderBy(f=>f.Category).Select(f=>$"[{f.Section}]\nF;{f.Name};\n\n"));
            if(content!=Include(previous.Files)&&content!=legacy) throw new IOException("The AIRAC include fragment was edited manually. Create a new output folder.");
        }
        replacements[include]=Encoding.UTF8.GetBytes(Include(managed.Values));
        Directory.CreateDirectory(directory);
        string staging=Path.Combine(directory,".airac-stage-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(staging);
        string? backup=null; var applied=new List<string>();
        try
        {
            foreach(var (path,bytes) in replacements) File.WriteAllBytes(Path.Combine(staging,Path.GetFileName(path)),bytes);
            foreach(var (path,old) in expected)
                if(old==null?File.Exists(path):!File.Exists(path)||!File.ReadAllBytes(path).SequenceEqual(old)) throw new IOException("An output file changed during AIRAC import. Retry the import.");
            if(update)
            {
                backup=BackupStore.PreserveBatch(expected);
            }
            foreach(string path in replacements.Keys)
            {
                var old=expected[path];
                if(old==null?File.Exists(path):!File.Exists(path)||!File.ReadAllBytes(path).SequenceEqual(old)) throw new IOException("An output file changed during AIRAC import. Retry the import.");
                File.Move(Path.Combine(staging,Path.GetFileName(path)),path,true); applied.Add(path);
            }
        }
        catch(Exception original)
        {
            var errors=new List<Exception>{original};
            foreach(string path in applied.AsEnumerable().Reverse())
            {
                try { if(expected[path] is {} bytes) File.WriteAllBytes(path,bytes); else File.Delete(path); } catch(Exception ex) { errors.Add(ex); }
            }
            if(errors.Count>1) throw new AggregateException("AIRAC import failed; backup files are available in "+backup,errors);
            throw;
        }
        finally { try { Directory.Delete(staging,true); } catch(IOException){} }
        return new(directory,plan.Files.Select(f=>Path.Combine(directory,f.Name)).Concat(retired).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),include);
    }
    static IEnumerable<AiracManagedFile> References(IEnumerable<AiracManagedFile> files)
    {
        var all=files.ToArray(); bool separated=all.Any(f=>f.Category is "airways_high" or "airways_low");
        return all.Where(f=>!separated||f.Category!="airways");
    }
    public static string Include(IEnumerable<AiracManagedFile> files)
        => "// AIRAC import include fragment\n"+string.Concat(References(files).GroupBy(f=>f.Section).OrderBy(g=>g.Key).Select(g=>$"[{g.Key}]\n"+string.Concat(g.OrderBy(f=>f.Category).Select(f=>$"F;{f.Name};\n"))+"\n"));
    public static string ConnectSector(string sectorText,string sectorPath,string directory)
    {
        var manifest=ReadManifest(directory)??throw new IOException("AIRAC import manifest is missing.");
        var rows=sectorText.Replace("\r\n","\n").Split('\n').ToList();
        if(manifest.Files.Any(f=>f.Category is "airways_high" or "airways_low")&&manifest.Files.FirstOrDefault(f=>f.Category=="airways") is {} combined)
        {
            string duplicate="F;"+Path.GetRelativePath(Path.GetDirectoryName(sectorPath)!,Path.Combine(directory,combined.Name)).Replace('\\','/')+";";
            rows.RemoveAll(r=>r.Trim().Replace('\\','/').Equals(duplicate,StringComparison.OrdinalIgnoreCase));
        }
        foreach(var group in References(manifest.Files).GroupBy(f=>f.Section))
        {
            var references=group.Select(f=>"F;"+Path.GetRelativePath(Path.GetDirectoryName(sectorPath)!,Path.Combine(directory,f.Name)).Replace('\\','/')+";").ToArray();
            int section=rows.FindIndex(r=>r.Trim().Equals("["+group.Key+"]",StringComparison.OrdinalIgnoreCase));
            if(section<0) { rows.Add("["+group.Key+"]"); rows.AddRange(references); rows.Add(""); }
            else
            {
                int end=section+1; while(end<rows.Count&&!rows[end].TrimStart().StartsWith('[')) end++;
                var missing=references.Where(r=>!rows.Skip(section+1).Take(end-section-1).Any(existing=>existing.Trim().Equals(r,StringComparison.OrdinalIgnoreCase))).ToArray();
                rows.InsertRange(end,missing);
            }
        }
        return string.Join('\n',rows);
    }
}
