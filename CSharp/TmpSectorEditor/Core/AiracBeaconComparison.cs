namespace TmpSectorEditor.Core;

public enum BeaconPreviewState { Previous, Added, Unchanged }
public sealed record AiracBeacon(string Kind,string Ident,GeoPoint Point,double? Frequency,string FrequencyText)
{
    public List<GeoPoint>? Geometry {get;init;}
    public string Attributes {get;init;}="";
}
public sealed record BeaconPreviewPoint(AiracBeacon Beacon,BeaconPreviewState State);

public static class AiracBeaconComparison
{
    static bool IsAirway(string name)=>System.Text.RegularExpressions.Regex.IsMatch(name,@"^[A-Za-z]{1,3}\s*\d+[A-Za-z0-9_.-]*$");
    public static List<AiracBeacon> Read(string text,string path,IReadOnlyDictionary<string,GeoPoint>? references=null)
    {
        var result=new List<AiracBeacon>(); string extension=Formats.Ext(path),section="",route=""; bool textGeometry=false;
        (string Route,GeoPoint Point)? previous=null;
        string Normal(string value)=>double.TryParse(value.Trim().Replace(',','.'),Coordinates.Invariant,out var number)?number.ToString("G12",Coordinates.Invariant):value.Trim().ToUpperInvariant();
        foreach(var (row,line,offset) in Geometry.Rows(text))
        {
            string trimmed=row.Trim();
            if(trimmed.StartsWith("//"))
            {
                previous=null;
                string comment=trimmed[2..].Trim();
                if(comment=="Text geometry") textGeometry=true;
                else if(!comment.StartsWith('@')&&!comment.StartsWith("AIRAC ")&&!comment.StartsWith("Drawn ")&&comment.Length>0)
                {route=comment;textGeometry=false;}
                continue;
            }
            string data=row.Split("//",2)[0].Trim();
            if(data.Length==0||data.StartsWith(';')) {previous=null;continue;}
            if(data.StartsWith('[')) {section=data.Trim('[',']').ToUpperInvariant();previous=null;route="";textGeometry=false;continue;}
            string effective=extension==".isc"?Formats.Sections.GetValueOrDefault(section,""):extension;
            var fields=data.Split(';',StringSplitOptions.TrimEntries); if(fields.Length<4||string.IsNullOrWhiteSpace(fields[0])) continue;
            Vertex? Get(int i)=>Geometry.Field(row,line,offset,i,references);
            string Field(int i,string fallback="")=>i<fields.Length&&!string.IsNullOrWhiteSpace(fields[i])?fields[i].Trim():fallback;
            if(effective is ".vor" or ".ndb")
            {
                var vertex=Get(2); if(vertex==null) continue; double? frequency=null;
                if(double.TryParse(fields[1].Trim().Replace(',','.'),Coordinates.Invariant,out double value)&&double.IsFinite(value)) frequency=value;
                result.Add(new(effective[1..],Field(0),vertex.Point,frequency,Field(1)));
            }
            else if(effective==".fix"&&Get(1) is {} fix)
                result.Add(new("fixes",Field(0),fix.Point,null,Field(3,"0")) {Attributes=Normal(Field(3,"0"))+"|"+Normal(Field(4,"0"))+"|"+Field(5).ToUpperInvariant()});
            else if(effective is ".apt" or ".ap"&&Get(3) is {} airport)
                result.Add(new("airports",Field(0),airport.Point,null,Field(5)+" · "+Field(1)+" ft") {Attributes=Normal(Field(1,"0"))+"|"+Normal(Field(2,"0"))+"|"+Field(5).ToUpperInvariant()});
            else if(effective==".gts"&&Get(2) is {} gate)
                result.Add(new("gates",Field(1)+" / "+Field(0),gate.Point,null,""));
            else if(Formats.IsRunwayRecord(effective,fields)&&Get(7) is {} end1&&Get(9) is {} end2)
            {
                string Runway(string id)=>System.Text.RegularExpressions.Regex.Replace(id.ToUpperInvariant(),@"^(\d)([LCRT]?)$","0$1$2");
                string first=Runway(Field(1)),second=Runway(Field(2)); bool reverse=string.CompareOrdinal(first,second)>0;
                var points=reverse?new List<GeoPoint>{end2.Point,end1.Point}:new List<GeoPoint>{end1.Point,end2.Point};
                string details=string.Join('|',new[]{reverse?4:3,reverse?3:4,reverse?6:5,reverse?5:6}.Select(i=>Normal(Field(i,"0"))));
                result.Add(new("runways",Field(0)+" / "+(reverse?second+"-"+first:first+"-"+second),points[0],null,details) {Geometry=points,Attributes=details});
            }
            else if(effective is ".awh" or ".awl" or ".hairway" or ".lairway" or ".awy" or ".txt")
            {
                // L records position route labels; they are not vertices or breaks.
                if(Field(0).Equals("L",StringComparison.OrdinalIgnoreCase)) continue;
                if(Field(0).Equals("T",StringComparison.OrdinalIgnoreCase)&&Field(1).Length>0&&(effective!=".txt"||IsAirway(Field(1)))&&Get(2) is {} point)
                {
                    if(previous is {} last&&last.Route==Field(1)) result.Add(new("airways",Field(1),last.Point,null,""){Geometry=[last.Point,point.Point]});
                    previous=(Field(1),point.Point);
                }
                else previous=null;
            }
            else if(effective==".geo"&&!textGeometry&&IsAirway(route)&&Get(0) is {} a&&Get(2) is {} b)
                result.Add(new("airways",route,a.Point,null,""){Geometry=[a.Point,b.Point]});
        }
        return result.DistinctBy(FullKey).ToList();
    }
    static string Key(AiracBeacon b)=>b.Kind.ToLowerInvariant()+"|"+(b.Kind=="airways"?System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(b.Ident.ToUpperInvariant(),@"\s+",""),@"_\d*$",""):b.Ident.ToUpperInvariant());
    static string FullKey(AiracBeacon b)
    {
        IEnumerable<string> coordinates=(b.Geometry??[b.Point]).Select(p=>p.Pair); if(b.Kind=="airways") coordinates=coordinates.Order(StringComparer.Ordinal);
        return Key(b)+"|"+string.Join(";",coordinates)+"|"+(b.Frequency?.ToString("G12",Coordinates.Invariant)??(b.Kind is "vor" or "ndb"?b.FrequencyText:""))+"|"+b.Attributes;
    }
    static bool Same(AiracBeacon a,AiracBeacon b)
    {
        if(a.Attributes!=b.Attributes) return false;
        bool Close(GeoPoint x,GeoPoint y)=>Coordinates.BearingDistance(x,y).Distance<=1;
        if(a.Geometry is {} ag&&b.Geometry is {} bg)
            return ag.Count==bg.Count&&(ag.Zip(bg,Close).All(v=>v)||a.Kind=="airways"&&ag.Zip(bg.AsEnumerable().Reverse(),Close).All(v=>v));
        if(a.Geometry!=null||b.Geometry!=null||!Close(a.Point,b.Point)) return false;
        return a.Kind is not "vor" and not "ndb" || (a.Frequency.HasValue&&b.Frequency.HasValue?Math.Abs(a.Frequency.Value-b.Frequency.Value)<.0005:a.FrequencyText.Equals(b.FrequencyText,StringComparison.OrdinalIgnoreCase));
    }
    public static List<BeaconPreviewPoint> Compare(IEnumerable<AiracBeacon> previous,IEnumerable<AiracBeacon> incoming)
    {
        var old=previous.DistinctBy(FullKey).GroupBy(Key).ToDictionary(g=>g.Key,g=>g.ToList()); var result=new List<BeaconPreviewPoint>();
        foreach(var next in incoming.DistinctBy(FullKey))
        {
            bool unchanged=false;
            var candidates=new List<List<AiracBeacon>>(); if(old.TryGetValue(Key(next),out var available)) candidates.Add(available);
            if(next.Kind=="airways")
            {
                if(next.Ident.Length==0) candidates.AddRange(old.Where(p=>p.Key.StartsWith("airways|")&&p.Key!=Key(next)).Select(p=>p.Value));
                else if(old.TryGetValue("airways|",out var unnamed)) candidates.Add(unnamed);
            }
            foreach(var candidate in candidates)
            {
                int index=candidate.FindIndex(b=>Same(b,next));
                if(index>=0) {candidate.RemoveAt(index);unchanged=true;break;}
            }
            result.Add(new(next,unchanged?BeaconPreviewState.Unchanged:BeaconPreviewState.Added));
        }
        result.AddRange(old.Values.SelectMany(v=>v).Select(b=>new BeaconPreviewPoint(b,BeaconPreviewState.Previous)));
        return result;
    }
    public static List<BeaconPreviewPoint> Build(AiracImportPlan plan,SectorProject project,AirspaceArea boundary,int mode,string destination)
    {
        var selected=plan.Files.ToArray();
        var kinds=selected.Select(f=>f.Category.StartsWith("airways")?"airways":f.Category).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var previous=new List<AiracBeacon>();
        if(mode==0)
        {
            foreach(var doc in project.Documents.Values)
                if(doc.Path!=null && (Formats.Ext(doc.Path) is ".vor" or ".ndb" or ".fix" or ".apt" or ".ap" or ".rw" or ".rwy" or ".gts" or ".awh" or ".awl" or ".hairway" or ".lairway" or ".awy" or ".isc" || Formats.Ext(doc.Path) is ".geo" or ".txt"&&(doc.Text.Contains(AiracImport.Begin("airways"))||System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(doc.Path),@"(^|[_\-.])(airways?|routes?|high|low)([_\-.]|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase)))) previous.AddRange(Read(doc.Text,doc.Path,project.References));
        }
        else foreach(var file in selected)
        {
            string path=Path.GetFullPath(mode==2?destination:Path.Combine(destination,file.Name));
            if(project.Documents.TryGetValue(path,out var doc)) previous.AddRange(Read(doc.Text,path,project.References));
            else if(File.Exists(path)) previous.AddRange(Read(Document.ReadText(path),path,project.References));
        }
        var filtered=new List<AiracBeacon>();
        foreach(var element in previous.Where(b=>kinds.Contains(b.Kind)))
        {
            if(element.Geometry is {} geometry)
            {
                var pieces=DangerZoneImport.ClipSegment(boundary,geometry[0],geometry[^1]);
                if(element.Kind=="airways") filtered.AddRange(pieces.Select(p=>element with {Point=p[0],Geometry=p}));
                else if(pieces.Count>0) filtered.Add(element);
            }
            else if(DangerZoneImport.Contains(boundary,element.Point)||element.Kind is "fixes" or "vor" or "ndb"&&DangerZoneImport.DistanceToBoundary(boundary,element.Point)<=AiracImport.NavigationPointToleranceMeters) filtered.Add(element);
        }
        var next=selected.SelectMany(f=>Read(f.Content,f.Name,project.References)).ToList();
        return Compare(filtered,next);
    }
}
