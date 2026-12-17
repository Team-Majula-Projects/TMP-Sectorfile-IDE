using System.Text;
using Microsoft.Data.Sqlite;

namespace TmpSectorEditor.Core;

public enum AirwayExportMode { Combined, Separated, Both, HighOnly, LowOnly }
public sealed record AiracImportOptions(bool Fixes=true,bool Vor=true,bool Ndb=true,bool Airports=true,bool Runways=true,bool Airways=true,bool Gates=true,AirwayExportMode AirwayFormat=AirwayExportMode.Combined);
public sealed record AiracImportFile(string Category,string Name,string Section,string Content,int Count);
public sealed record AiracImportPlan(string Version,string Hash,string Fir,List<AiracImportFile> Files,List<string> Warnings)
{
    public string? ReplacementHash { get; init; }
    public string? ReplacementPath { get; init; }
}

public static class AiracImport
{
    public const double NavigationPointToleranceMeters=1000;
    public static string Begin(string category)=>"// @airac begin "+category;
    public static string End(string category)=>"// @airac end "+category;
    static string Safe(string? text)=> (text??"").Replace(';',' ').Replace('\r',' ').Replace('\n',' ').Replace("//"," ").Trim();
    public static AiracImportPlan Build(AiracDatabase database,AirspaceArea fir,AiracImportOptions options,CancellationToken token)
    {
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database.Path,Mode=SqliteOpenMode.ReadOnly,Pooling=false }.ToString()); db.Open();
        var files=new List<AiracImportFile>(); var warnings=new List<string>(); int skipped=0;
        var outer=fir.Rings[0]; double origin=outer[0].Lon;
        double X(double lon)=>((lon-origin+540)%360)-180;
        double minX=outer.Min(p=>X(p.Lon)),maxX=outer.Max(p=>X(p.Lon)),minY=outer.Min(p=>p.Lat),maxY=outer.Max(p=>p.Lat);
        bool InBounds(GeoPoint p,double meters)
        {
            double y=meters/Coordinates.Unit,x=y/Coordinates.Factor(p.Lat);
            return p.Lat>=minY-y&&p.Lat<=maxY+y&&X(p.Lon)>=minX-x&&X(p.Lon)<=maxX+x;
        }
        bool MayCross(GeoPoint a,GeoPoint b)=>Math.Max(a.Lat,b.Lat)>=minY&&Math.Min(a.Lat,b.Lat)<=maxY&&Math.Max(X(a.Lon),X(b.Lon))>=minX&&Math.Min(X(a.Lon),X(b.Lon))<=maxX;
        void Read(string sql,Action<SqliteDataReader> action)
        {
            using var command=db.CreateCommand(); command.CommandText=sql; using var rows=command.ExecuteReader();
            while(rows.Read()) { token.ThrowIfCancellationRequested(); action(rows); }
        }
        bool Point(SqliteDataReader row,int offset,out GeoPoint point,bool navigation=false)
        {
            point=new(row.GetDouble(offset+1),row.GetDouble(offset));
            return point.IsValid && InBounds(point,navigation?NavigationPointToleranceMeters:0)
                && (DangerZoneImport.Contains(fir,point)||navigation&&DangerZoneImport.DistanceToBoundary(fir,point)<=NavigationPointToleranceMeters+1e-6);
        }
        void Add(string category,string name,string section,IEnumerable<string> lines)
        {
            var rows=lines.Distinct().ToArray();
            string body=Begin(category)+"\n// AIRAC "+database.Version+" · "+Safe(fir.Name)+"\n"+string.Join('\n',rows)+(rows.Length>0?"\n":"")+End(category)+"\n";
            files.Add(new(category,name,section,body,rows.Length));
        }
        if(options.Fixes)
        {
            var points=new Dictionary<string,(GeoPoint Point,int Type)>();
            Read("SELECT ident,latitude,longitude,airport_ident FROM fixes ORDER BY record_index",r=>
            {
                if(!Point(r,1,out var p,true)||r.IsDBNull(0)) return; string id=Safe(r.GetString(0)); int type=r.IsDBNull(3)?0:1;
                string key=id+";"+p.Pair;
                if(points.TryGetValue(key,out var old)&&old.Type!=type) type=2;
                points[key]=(p,type);
            });
            Add("fixes","fixes.fix","FIXES",points.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+$";{p.Value.Type};0;"));
            int duplicateNames=points.Keys.GroupBy(k=>k.Split(';')[0]).Count(g=>g.Count()>1);
            if(duplicateNames>0) warnings.Add($"Duplicate FIX names at different coordinates: {duplicateNames}. Review references before using them.");
        }
        if(options.Vor||options.Ndb)
        {
            var vor=new List<string>(); var ndb=new List<string>();
            Read("SELECT ident,latitude,longitude,type_code,frequency FROM navaids ORDER BY record_index",r=>
            {
                if(!Point(r,1,out var p,true)||r.IsDBNull(0)||r.IsDBNull(4)) return; string id=Safe(r.GetString(0)); int type=r.GetInt32(3);
                string value=$"{id};{r.GetDouble(4).ToString("F3",Coordinates.Invariant)};{p.Pair};0;";
                if(type==0) vor.Add(value); else if(type==1) ndb.Add(value); else skipped++;
            });
            if(options.Vor) Add("vor","navaids.vor","VOR",vor);
            if(options.Ndb) Add("ndb","navaids.ndb","NDB",ndb);
        }
        if(options.Airports)
        {
            var airports=new List<string>();
            Read("SELECT ident,latitude,longitude,elevation_ft,transition_altitude_ft,name FROM airports ORDER BY record_index",r=>
            {
                if(!Point(r,1,out var p)||r.IsDBNull(0)) return; string id=Safe(r.GetString(0)); if(id.Length!=4) {skipped++;return;}
                airports.Add($"{id};{r.GetInt32(3)};{r.GetInt32(4)};{p.Pair};{Safe(r.GetString(5))};2;");
            });
            Add("airports","airports.apt","AIRPORTS",airports);
        }
        if(options.Runways)
        {
            var runways=new List<string>();
            Read("SELECT airport_ident,end1_ident,end2_ident,end1_elevation_ft,end2_elevation_ft,end1_course_degrees,end2_course_degrees,end1_latitude,end1_longitude,end2_latitude,end2_longitude FROM runways ORDER BY record_index",r=>
            {
                var a=new GeoPoint(r.GetDouble(8),r.GetDouble(7)); var b=new GeoPoint(r.GetDouble(10),r.GetDouble(9));
                if(!MayCross(a,b)||DangerZoneImport.ClipSegment(fir,a,b).Count==0) return;
                if(r.IsDBNull(0)||r.IsDBNull(1)||r.IsDBNull(2)||r.GetString(0).Length!=4) {skipped++;return;}
                runways.Add($"{Safe(r.GetString(0))};{Safe(r.GetString(1))};{Safe(r.GetString(2))};{r.GetInt32(3)};{r.GetInt32(4)};{r.GetInt32(5)};{r.GetInt32(6)};{a.Pair};{b.Pair};");
            });
            Add("runways","runways.rw","RUNWAY",runways);
        }
        if(options.Gates)
        {
            var gates=new List<string>();
            Read("SELECT ident,latitude,longitude,gate_ident FROM gates ORDER BY record_index",r=>
            {
                if(!Point(r,1,out var p)) return;
                if(r.IsDBNull(0)||r.IsDBNull(3)||r.GetString(0).Length!=4) {skipped++;return;}
                gates.Add($"{Safe(r.GetString(3))};{Safe(r.GetString(0))};{p.Pair};");
            });
            Add("gates","gates.gts","GATES",gates);
        }
        if(options.Airways)
        {
            bool exportCombined = options.AirwayFormat is AirwayExportMode.Combined or AirwayExportMode.Both;
            bool exportHigh = options.AirwayFormat is AirwayExportMode.Separated or AirwayExportMode.Both or AirwayExportMode.HighOnly;
            bool exportLow = options.AirwayFormat is AirwayExportMode.Separated or AirwayExportMode.Both or AirwayExportMode.LowOnly;
            var combined=new StringBuilder(); var high=new StringBuilder(); var low=new StringBuilder();
            (string Name,int Sequence,GeoPoint Point,int Flags)? previous=null; int segments=0,highCount=0,lowCount=0;
            Read("SELECT airway_ident,sequence_encoded_be,latitude,longitude,flags_raw FROM airways ORDER BY record_index",r=>
            {
                if(r.IsDBNull(0)) { previous=null;return; }
                string name=Safe(r.GetString(0)); int sequence=r.GetInt32(1); var point=new GeoPoint(r.GetDouble(3),r.GetDouble(2));
                if(previous is {} last && last.Name==name && sequence==last.Sequence+1 && (last.Flags&3)!=0 && point.IsValid && last.Point.IsValid && MayCross(last.Point,point))
                {
                    foreach(var piece in DangerZoneImport.ClipSegment(fir,last.Point,point))
                    {
                        if(Coordinates.BearingDistance(piece[0],piece[1]).Distance<.01) continue;
                        string track=$"T;{name};{piece[0].Pair};\nT;{name};{piece[1].Pair};\n\n";
                        if(exportCombined) { combined.Append(track); segments++; }
                        if(exportHigh && (last.Flags&2)!=0) {high.Append(track);highCount++;}
                        if(exportLow && (last.Flags&1)!=0) {low.Append(track);lowCount++;}
                    }
                }
                previous=(name,sequence,point,r.GetInt32(4));
            });
            void Tracks(string category,string name,string section,StringBuilder content,int count)
            {
                files.Add(new(category,name,section,Begin(category)+"\n// AIRAC "+database.Version+" · "+Safe(fir.Name)+"\n"+content+End(category)+"\n",count));
            }
            if(exportCombined) Tracks("airways","airways.awy","HIGH AIRWAY",combined,segments);
            if(exportHigh) Tracks("airways_high","airways.awh","HIGH AIRWAY",high,highCount);
            if(exportLow) Tracks("airways_low","airways.awl","LOW AIRWAY",low,lowCount);
        }
        if(skipped>0) warnings.Add($"Records with unavailable or incompatible identifiers skipped: {skipped}.");
        return new(database.Version,database.Sha256,fir.Name,files,warnings);
    }

}
