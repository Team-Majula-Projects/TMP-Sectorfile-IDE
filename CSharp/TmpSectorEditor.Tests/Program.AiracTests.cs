using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunAiracTests(string temp)
    {
        Run("colour scheme defaults persistence and reset",()=>
        {
            string settings=Path.Combine(temp,"scheme-preferences.json"), scheme=Path.Combine(temp,"chosen.clr");
            string grassFile=Path.Combine(temp,"airport-grass.tfl");
            const string grass="STATIC;<AIRPORT>;1;<AIRPORT>;\n54;55;\n54;56;\n55;56;\n";
            File.WriteAllText(grassFile,grass);
            File.WriteAllText(scheme,"RADARBACK=#123456\nAPRON=#abcdef\nAIRPORT=#969696\nAIRPORTLABEL=#badaff\n");
            var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            using(var main=new MainWindow(settings))
            {
                Check(main.Project.Colors["RADARBACK"]=="#171717","default is dark without external auto-load");
                typeof(MainWindow).GetMethod("ApplyColorScheme",flags)!.Invoke(main,[scheme]);
                Check(main.Project.Colors["APRON"]=="#abcdef"&&new Preferences(settings).ColorSchemePath==scheme,"selected scheme applied and persisted");
            }
            using(var main=new MainWindow(settings))
            {
                main.OpenFile(grassFile);
                var fill=main.Project.Shapes(main.Current).Single().Fill;
                Check(main.Project.Colors["RADARBACK"]=="#123456" && Formats.ResolveColor(fill,main.Project.Colors).ToArgb()==Color.FromArgb(150,150,150).ToArgb(),"selected scheme restored including airport ground");
                try {main.Project.ApplyScheme(Path.Combine(temp,"absent.clr"));} catch(IOException){}
                Check(main.Project.Colors["RADARBACK"]=="#123456","failed load preserves colours");
                typeof(MainWindow).GetMethod("RestoreColorScheme",flags)!.Invoke(main,null);
                Check(main.Project.Colors["RADARBACK"]=="#171717"&&new Preferences(settings).ColorSchemePath==null,"reset clears persisted selection");
                Check(Formats.ResolveColor(fill,main.Project.Colors).ToArgb()==Color.FromArgb(58,99,0).ToArgb() &&
                    main.Project.Colors["AIRPORTLABEL"]=="#b5b5b5" && main.Current.Text==grass,"reset restores green ground and separate airport labels without changing sector data");
            }
        });
        Run("AIRAC and restricted zones are edit-mode map tools",()=>
        {
            using var main=new MainWindow(Path.Combine(temp,"airac-tool-settings.json")) {ShowInTaskbar=false,Opacity=0}; main.Show(); Application.DoEvents();
            var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
            var toolbar=(FlowLayoutPanel)typeof(MainWindow).GetField("mapTools",flags)!.GetValue(main)!;
            var buttons=(Dictionary<MapTool,IconButton>)typeof(MainWindow).GetField("toolButtons",flags)!.GetValue(main)!;
            IEnumerable<Control> Descendants(Control parent)=>parent.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Descendants(c)));
            var editing=Descendants(main).OfType<ComboBox>().Single(c=>c.Name=="map-edit-mode");
            foreach(var (tool,title) in new[]{(MapTool.AiracImport,"Import AIRAC within FIR"),(MapTool.ZonesImport,"Special use airspace")})
            {
            var button=buttons[tool]; Check(button.Parent==toolbar&&!button.Visible,"import belongs to editing toolbar"); editing.SelectedIndex=2;
            Check(button.Visible&&main.Map.Editing,"import available in edit mode");
            using var timer=new System.Windows.Forms.Timer {Interval=200}; bool opened=false;
            timer.Tick+=(_,_)=> {var dialog=Application.OpenForms.OfType<DialogWindow>().FirstOrDefault(w=>w.Text==main.L.T(title)); if(dialog!=null){opened=true;timer.Stop();dialog.Close();}};
            timer.Start(); button.PerformClick();
            Check(opened&&main.Map.Tool==tool&&button.Checked,"tool selected and dialog opened");
            editing.SelectedIndex=0; Check(!button.Visible&&!main.Map.Editing,"leaving edit mode hides tool");
            }
        });
        string database=Path.Combine(temp,"airac-fixture.sqlite");
        using(var db=new SqliteConnection("Data Source="+database+";Pooling=False"))
        {
            db.Open(); using var cmd=db.CreateCommand();
            cmd.CommandText="""
                PRAGMA user_version=2;
                CREATE TABLE metadata(key TEXT PRIMARY KEY,value TEXT); INSERT INTO metadata VALUES('version','261001');
                CREATE TABLE fixes(record_index INTEGER,ident TEXT,latitude REAL,longitude REAL,airport_ident TEXT);
                INSERT INTO fixes VALUES(0,'DUP',1,1,NULL),(1,'DUP',1,1,'TEST'),(2,'OUT',20,20,NULL),(3,'NEAR',2,4.005,NULL),(4,'FAR',2,4.02,NULL);
                CREATE TABLE airports(record_index INTEGER,ident TEXT,latitude REAL,longitude REAL,elevation_ft INTEGER,transition_altitude_ft INTEGER,name TEXT);
                INSERT INTO airports VALUES(0,'TEST',1,1,100,3000,'Test airport'),(1,'OUTS',20,20,0,0,'Outside');
                CREATE TABLE navaids(record_index INTEGER,ident TEXT,latitude REAL,longitude REAL,type_code INTEGER,frequency REAL);
                INSERT INTO navaids VALUES(0,'VOR',2,2,0,113.8),(1,'NDB',1.5,1.5,1,347),(2,'EDGE',2,4.008,0,115.1),(3,'AWAY',2,4.02,0,115.2);
                CREATE TABLE gates(record_index INTEGER,ident TEXT,latitude REAL,longitude REAL,gate_ident TEXT);
                INSERT INTO gates VALUES(0,'TEST',1.4,1.4,'A1');
                CREATE TABLE runways(record_index INTEGER,airport_ident TEXT,end1_ident TEXT,end2_ident TEXT,end1_elevation_ft INTEGER,end2_elevation_ft INTEGER,end1_course_degrees INTEGER,end2_course_degrees INTEGER,end1_latitude REAL,end1_longitude REAL,end2_latitude REAL,end2_longitude REAL);
                INSERT INTO runways VALUES(0,'TEST','09','27',100,101,90,270,1,-1,1,1);
                CREATE TABLE airways(record_index INTEGER,airway_ident TEXT,sequence_encoded_be INTEGER,latitude REAL,longitude REAL,flags_raw INTEGER);
                INSERT INTO airways VALUES(0,'R1',1,2,-1,3),(1,'R1',2,2,5,0),(2,'R1',10,1,1,1),(3,'R1',11,1,2,0),(4,'R1',1,3,1,2),(5,'R1',2,3,2,0),(6,'R1',3,3,3,0);
                """;
            cmd.ExecuteNonQuery();
        }
        string hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(database)));
        var airac=new AiracDatabase(database,"261001",2,hash);
        var fir=new AirspaceArea("TEST FIR",[new List<GeoPoint>{new(0,0),new(4,0),new(4,4),new(0,4)}]);
        AiracImportPlan? plan=null;
        Run("AIRAC categories FIR clipping and route discontinuities",()=>
        {
            plan=AiracImport.Build(airac,fir,new AiracImportOptions(),CancellationToken.None);
            Check(plan.Files.Count==7,"all categories produce seven native files");
            Check(plan.Files.Single(f=>f.Category=="fixes").Content.Contains(";2;0;"),"enroute and terminal waypoint merged as both");
            Check(plan.Files.Single(f=>f.Category=="fixes").Count==2 && plan.Files.Single(f=>f.Category=="airports").Count==1,"outside records excluded except navigation points within 1 km");
            Check(plan.Files.Single(f=>f.Category=="vor").Count==2 && plan.Files.Single(f=>f.Category=="fixes").Content.Contains("NEAR;") && !plan.Files.Single(f=>f.Category=="fixes").Content.Contains("FAR;"),"FIX and VOR within tolerance included, farther points excluded");
            double distance=DangerZoneImport.DistanceToBoundary(fir,new GeoPoint(4+1000/Coordinates.Unit/Coordinates.Factor(2),2));
            Near(distance,1000,.01);
            Check(plan.Files.Single(f=>f.Category=="airways").Count==3,"three continuous segments, no joining sequence gaps or resets");
            var routes=Geometry.Parse(plan.Files.Single(f=>f.Category=="airways").Content,"airways.awy");
            Check(routes.SelectMany(s=>s.Vertices).All(v=>DangerZoneImport.Contains(fir,v.Point)),"airway edges clipped to FIR");
            var project=new SectorProject(); project.RefreshSymbols();
            foreach(var file in plan.Files) Check(!Diagnostics.Check(file.Name,file.Content,project).Any(),"valid sector output "+file.Name);
            var concave=new AirspaceArea("concave",[new List<GeoPoint>{new(0,0),new(4,0),new(4,4),new(3,4),new(3,1),new(1,1),new(1,4),new(0,4)}]);
            Check(DangerZoneImport.ClipSegment(concave,new(-1,2),new(5,2)).Count==2,"concave FIR produces disconnected clipped pieces");
        });
        Run("AIRAC native airway formats levels breaks and GEO migration",()=>
        {
            var split=AiracImport.Build(airac,fir,new AiracImportOptions(AirwayFormat:AirwayExportMode.Separated),CancellationToken.None);
            var both=AiracImport.Build(airac,fir,new AiracImportOptions(AirwayFormat:AirwayExportMode.Both),CancellationToken.None);
            Check(split.Files.Count==8&&both.Files.Count==9,"split and combined alternatives available");
            Check(split.Files.Single(f=>f.Category=="airways_high").Count==2&&split.Files.Single(f=>f.Category=="airways_low").Count==2,"upper lower and shared segments follow source flags");
            foreach(var (mode,category) in new[]{(AirwayExportMode.HighOnly,"airways_high"),(AirwayExportMode.LowOnly,"airways_low")})
            {
                var options=new AiracImportOptions(Fixes:false,Vor:false,Ndb:false,Airports:false,Runways:false,Gates:false,AirwayFormat:mode);
                var single=AiracImport.Build(airac,fir,options,CancellationToken.None).Files.Single();
                Check(single==split.Files.Single(file=>file.Category==category),"an individual airway type keeps the same segments as before");
            }
            var project=new SectorProject(); project.RefreshSymbols();
            foreach(var file in both.Files.Where(f=>f.Category.StartsWith("airways")))
            {
                Check(!file.Content.Contains("Text geometry")&&!file.Content.Contains(";DEFA;"),"no vector text or GEO segments");
                Check(file.Content.Contains("T;R1;"),"name embedded in native track records");
                Check(Geometry.Parse(file.Content,file.Name).Count==file.Count,"every native segment remains disconnected across source breaks");
                Check(!Diagnostics.Check(file.Name,file.Content,project).Any(),"native airway output validates");
            }
            string output=Path.Combine(temp,"airac-both-formats"); AiracImportWriter.Write(both,output,false);
            string include=File.ReadAllText(Path.Combine(output,"airac-include.isc"));
            Check(!include.Contains("F;airways.awy;")&&include.Contains("F;airways.awh;")&&include.Contains("F;airways.awl;"),"combined alternative not connected twice");
            var native=plan!.Files.Single(f=>f.Category=="airways");
            var legacy=native with{Name="airways.geo",Section="GEO",Content=AiracImport.Begin("airways")+"\n// Text geometry\n1;1;2;2;DEFA;\n"+AiracImport.End("airways")+"\n"};
            string migrate=Path.Combine(temp,"airac-legacy-migrate");
            AiracImportWriter.Write(plan with{Files=[legacy]},migrate,false); File.AppendAllText(Path.Combine(migrate,"airways.geo"),"// manual text\n");
            AiracImportWriter.Write(plan with{Files=[native]},migrate,true);
            Check(File.ReadAllText(Path.Combine(migrate,"airways.geo"))=="// manual text\n"&&File.Exists(Path.Combine(migrate,"airways.awy")),"old generated GEO text removed while manual content preserved");
        });
        Run("AIRAC VOR and NDB selected and updated independently",()=>
        {
            var vor=AiracImport.Build(airac,fir,new AiracImportOptions(Fixes:false,Vor:true,Ndb:false,Airports:false,Runways:false,Airways:false,Gates:false),CancellationToken.None);
            var ndb=AiracImport.Build(airac,fir,new AiracImportOptions(Fixes:false,Vor:false,Ndb:true,Airports:false,Runways:false,Airways:false,Gates:false),CancellationToken.None);
            Check(vor.Files.Count==1&&vor.Files[0].Category=="vor"&&vor.Files[0].Count==2,"VOR-only selection");
            Check(ndb.Files.Count==1&&ndb.Files[0].Category=="ndb"&&ndb.Files[0].Count==1,"NDB-only selection");
            string output=Path.Combine(temp,"airac-independent-radios"); AiracImportWriter.Write(plan!,output,false);
            string other=Path.Combine(output,"navaids.ndb"); byte[] saved=File.ReadAllBytes(other);
            AiracImportWriter.Write(vor,output,true);
            Check(File.ReadAllBytes(other).SequenceEqual(saved),"VOR update leaves NDB file untouched");
        });
        Run("AIRAC beacon comparison existing new unchanged and changed versions",()=>
        {
            string old="KEEP;113.800;1;1;0;\nMOVE;114.000;1;2;0;\nFREQ;115.000;2;1;0;\nOLD;116.000;3;3;0;\n";
            string next="keep;113.8;1;1;0;\nMOVE;114;1;2.1;0;\nFREQ;115.5;2;1;0;\nNEW;117;2;2;0;\n";
            var original=AiracBeaconComparison.Read(old,"old.vor"); var incoming=AiracBeaconComparison.Read(next,"new.vor");
            var changes=AiracBeaconComparison.Compare(original,incoming);
            Check(changes.Count(b=>b.State==BeaconPreviewState.Unchanged)==1,"numeric frequency and case normalisation");
            Check(changes.Count(b=>b.State==BeaconPreviewState.Previous)==3 && changes.Count(b=>b.State==BeaconPreviewState.Added)==3,"removed added relocated and changed-frequency beacons represented");
            Check(changes.Count(b=>b.Beacon.Ident=="FREQ")==2,"frequency-only change retains both old and new versions");
            var repeated=AiracBeaconComparison.Compare(original.Concat(AiracBeaconComparison.Read(old.Replace("113.800","113.8"),"duplicate.vor")),incoming);
            Check(repeated.Count==changes.Count,"duplicate sector records do not create false old markers");
            Check(AiracBeaconComparison.Read("[NDB]\nKEEP;347;1;1;0;\n[VOR]\nKEEP;113.8;1;1;0;\n","sector.isc").Count==2,"inline ISC VOR and NDB kept separate");
            var project=new SectorProject(); string path=Path.Combine(temp,"compare.vor"); File.WriteAllText(path,old); project.Open(path);
            var comparisonPlan=new AiracImportPlan("261001","hash","TEST FIR",[new("vor","navaids.vor","VOR",next,4)],[]);
            Check(AiracBeaconComparison.Build(comparisonPlan,project,fir,0,"").Count==7,"new dataset compares existing loaded sector");
            string folder=Path.Combine(temp,"compare-existing"); Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder,"navaids.vor"),old);
            Check(AiracBeaconComparison.Build(comparisonPlan,project,fir,1,folder).Count==7,"update compares actual output folder");
            Check(AiracBeaconComparison.Build(comparisonPlan,project,fir,2,path).Count==7,"single-file replacement compares selected file");
            Check(comparisonPlan.Files[0].Content==next,"comparison never changes exported data");
        });
        Run("AIRAC comparison covers every imported category and native airways",()=>
        {
            var all=plan!.Files.SelectMany(f=>AiracBeaconComparison.Read(f.Content,f.Name)).ToList();
            Check(new[]{"fixes","vor","ndb","airports","runways","airways","gates"}.All(k=>all.Any(e=>e.Kind==k)),"all seven file categories compared");
            Check(AiracBeaconComparison.Compare(all,all).All(e=>e.State==BeaconPreviewState.Unchanged),"identical dataset entirely unchanged");
            var changed=all.Select(e=>e.Kind=="airports"?e with{Attributes="changed name or elevation"}:e.Kind=="runways"?e with{Attributes="changed threshold elevation"}:e).ToList();
            var result=AiracBeaconComparison.Compare(all,changed);
            Check(result.Count(e=>e.State==BeaconPreviewState.Previous)==2&&result.Count(e=>e.State==BeaconPreviewState.Added)==2,"airport and runway metadata changes detected");
            var segment=all.First(e=>e.Kind=="airways");
            Check(AiracBeaconComparison.Compare([segment],[segment with{Point=segment.Geometry![^1],Geometry=segment.Geometry.AsEnumerable().Reverse().ToList()}]).Single().State==BeaconPreviewState.Unchanged,"airway direction reversal does not create a false change");
            string native="T;R1_1;A;A;\nT;R1_1;B;B;\n";
            var references=new Dictionary<string,GeoPoint>{{"A",new(1,1)},{"B",new(2,2)}};
            Check(AiracBeaconComparison.Read(native,"old.awy",references).Single().Kind=="airways","legacy airway files with named points supported");
            string withLabels="//R1\nT;R1;1;1;\nT;R1;2;2;\nL;R1;1.5;1.5;\nT;R1;3;3;\nL;R1;2.5;2.5;\n";
            Check(AiracBeaconComparison.Read(withLabels,"old.awy").Count==2,"L labels do not break native route chains");
            string spaced=withLabels.Replace("R1","UV 200");
            var spacedRoutes=AiracBeaconComparison.Read(spaced,"old.awh");
            Check(spacedRoutes.Count==2,"official UV 200 route identifier accepted");
            Check(AiracBeaconComparison.Compare(spacedRoutes,AiracBeaconComparison.Read(spaced.Replace("UV 200","UV200"),"new.awh")).All(p=>p.State==BeaconPreviewState.Unchanged),"route identifier spacing does not create a false change");
            Check(Geometry.Parse(spaced,"old.awh").Single(s=>s.Vertices.Count>1).Vertices.Count==3,"map route remains connected across L labels");
            string mixed=withLabels+"\n//UWKE_CTA\nT;UWKE_CTA;1;1;\nT;UWKE_CTA;2;2;\nT;UWKE_CTA;3;1;\n\nT;<ARTCC Id>;1;1;\nT;<ARTCC Id>;2;2;\n";
            Check(AiracBeaconComparison.Read(mixed,"uwww-high.txt").Count==2,"mixed HIGH TXT excludes CTA and ARTCC outlines");
            Check(AiracBeaconComparison.Read("//UWKE_CTA\n1;1;2;2;DEFA;\n//Circle\n2;2;3;3;DEFA;\n","airways.geo").Count==0,"unrelated GEO shapes are not legacy airways");
            Check(AiracBeaconComparison.Read("T;R1;1;1;\nT;R1;2;2;\n//new independent chain\nT;R1;3;3;\nT;R1;4;4;\n","old.awy").Count==2,"comment boundary prevents artificial route joins");
            string labelled="// R1\n1;1;2;2;DEFA;\n"+Figures.Text("R1",new(1.5,1.5),100,false,"DEFA");
            Check(AiracBeaconComparison.Read(labelled,"airways.geo").Count==1,"vector label strokes are not mistaken for route segments");
            var project=new SectorProject(); string folder=Path.Combine(temp,"all-comparison"); AiracImportWriter.Write(plan,folder,false);
            foreach(var file in plan.Files) project.Open(Path.Combine(folder,file.Name));
            var baseline=AiracBeaconComparison.Build(plan,project,fir,0,"");
            Check(baseline.Count==all.Count&&baseline.All(e=>e.State==BeaconPreviewState.Unchanged),"full loaded sector compared without false changes");
            Check(AiracBeaconComparison.Build(plan,project,fir,1,folder).All(e=>e.State==BeaconPreviewState.Unchanged),"all output-folder categories compared");
        });
        Run("AIRAC writer updates imports preserves manual data and links ISC",()=>
        {
            Check(plan!=null,"plan prepared"); string output=Path.Combine(temp,"airac-output");
            var initial=AiracImportWriter.Write(plan!,output,false);
            string fixes=initial.Files.Single(p=>p.EndsWith(".fix"));
            File.AppendAllText(fixes,"// manual outside import\nUSER;N001.00.00.000;E001.00.00.000;0;0;\n");
            var next=plan! with { Version="261101",Files=plan.Files.Select(f=>f with { Content=f.Content.Replace("AIRAC 261001","AIRAC 261101") }).ToList() };
            AiracImportWriter.Write(next,output,true);
            Check(File.ReadAllText(fixes).Contains("manual outside import") && File.ReadAllText(fixes).Contains("AIRAC 261101"),"manual content kept and managed block replaced");
            Check(Directory.Exists(Path.Combine(BackupStore.Root,"AIRAC")) && Directory.GetDirectories(output,".airac-backup-*").Length==0,"update backup created only in program folder");
            string sector=Path.Combine(temp,"connected.isc"); File.WriteAllText(sector,"[FIXES]\n// keep existing\n[INFO]\n");
            string connected=AiracImportWriter.ConnectSector(File.ReadAllText(sector),sector,output);
            Check(connected==AiracImportWriter.ConnectSector(connected,sector,output),"ISC connection idempotent");
            Check(connected.Contains("// keep existing") && !Diagnostics.Check(sector,connected,new SectorProject()).Any(p=>p.Message.StartsWith("Duplicate section")),"existing sector sections preserved");
            File.WriteAllText(sector,connected); var project=new SectorProject(); project.OpenSector(sector);
            Check(project.Missing.Count==0 && project.Documents.Values.Any(d=>d.Path==fixes),"all imported references resolve on reopen");
            File.WriteAllText(fixes,File.ReadAllText(fixes).Replace("// AIRAC 261101","// manually edited block"));
            bool rejected=false; try { AiracImportWriter.Write(next,output,true); } catch(IOException) {rejected=true;}
            Check(rejected && File.ReadAllText(fixes).Contains("manually edited block"),"manual block changes block destructive update");
        });
        Run("AIRAC replaces one existing file without a backup and protects later edits",()=>
        {
            string target=Path.Combine(temp,"replace-specific.vor"),other=Path.Combine(temp,"keep-specific.ndb");
            byte[] original=System.Text.Encoding.UTF8.GetBytes("// old manually maintained VOR file\nOLD;110.000;1;1;0;\n");
            File.WriteAllBytes(target,original); File.WriteAllText(other,"unchanged");
            var selected=AiracImportWriter.PrepareReplacement(plan!,target);
            Check(selected.Files.Count==1&&selected.Files[0].Category=="vor","only matching file category selected");
            string otherVor=Path.Combine(temp,"other-identical.vor"); File.WriteAllBytes(otherVor,original);
            bool wrongTarget=false; try{AiracImportWriter.ReplaceFile(selected,otherVor);}catch(FormatException){wrongTarget=true;}
            Check(wrongTarget && File.ReadAllBytes(otherVor).SequenceEqual(original),"a preview cannot be reused for a different file with identical content");
            string[] BackupFiles() => Directory.Exists(BackupStore.Root) ? Directory.GetFiles(BackupStore.Root,"*",SearchOption.AllDirectories).Order().ToArray() : [];
            var before=BackupFiles();
            AiracImportWriter.ReplaceFile(selected,target);
            Check(BackupFiles().SequenceEqual(before),"replacement creates no backup file or metadata");
            Check(File.ReadAllText(target)==selected.Files[0].Content&&File.ReadAllText(other)=="unchanged","only selected file replaced with new AIRAC");
            selected=AiracImportWriter.PrepareReplacement(plan!,target); File.AppendAllText(target,"// external edit\n");
            bool rejected=false; try{AiracImportWriter.ReplaceFile(selected,target);}catch(IOException){rejected=true;}
            Check(rejected&&File.ReadAllText(target).Contains("external edit"),"changes after preview prevent overwrite");
        });
        Run("AIRAC client hash validation cache and corrupt response",()=>
        {
            byte[] bytes=File.ReadAllBytes(database);
            using var handler=new AiracFixtureHandler(bytes); using var http=new HttpClient(handler); using var client=new AiracClient(http,Path.Combine(temp,"airac-cache"));
            var loaded=Task.Run(()=>client.LoadAsync("https://airac.test",null,CancellationToken.None)).GetAwaiter().GetResult();
            Check(loaded.Version=="261001" && handler.Downloads==1,"verified SQLite downloaded");
            Task.Run(()=>client.LoadAsync("https://airac.test",null,CancellationToken.None)).GetAwaiter().GetResult();
            Check(handler.Downloads==1,"validated cache avoids second download");
            using var badHandler=new AiracFixtureHandler(bytes) { Corrupt=true }; using var badHttp=new HttpClient(badHandler); string cache=Path.Combine(temp,"bad-airac-cache"); using var badClient=new AiracClient(badHttp,cache);
            bool rejected=false; try { Task.Run(()=>badClient.LoadAsync("https://airac.test",null,CancellationToken.None)).GetAwaiter().GetResult(); } catch(FormatException) {rejected=true;}
            Check(rejected && badHandler.Downloads==2 && !Directory.EnumerateFiles(cache).Any(),"mismatched response retried and never cached");
        });
        foreach (string extension in new[]{".vor",".ap",".rwy"}) Run("AIRAC import dialog replaces only the selected "+extension+" file",()=>
        {
            string settings=Path.Combine(temp,"airac-ui-settings.json");
            new Preferences(settings) { Language="ru",Autosave=false }.Save();
            string folder=Path.Combine(temp,"airac-single-"+extension[1..]); Directory.CreateDirectory(folder);
            string boundary=Path.Combine(folder,"airac-ui.fir"); File.WriteAllText(boundary,"T;TEST FIR;0;0;\nT;TEST FIR;0;4;\nT;TEST FIR;4;4;\nT;TEST FIR;4;0;\nT;TEST FIR;0;0;\n");
            string target=Path.Combine(folder,"target"+extension);
            bool vor=extension==".vor";
            bool runway=extension==".rwy";
            string category=vor?"vor":runway?"runways":"airports";
            string caption=vor?"VOR":runway?"Runways":"Airports";
            File.WriteAllText(target,vor?"VOR;113.8;2;2;0;\nREMOVED;116;3;3;0;\n":
                runway?"TEST;09;27;100;101;90;270;1;0;1;1;\n":"OLDX;0;0;2;2;Previous airport;2;\n");
            string isc=Path.Combine(folder,"sector.isc"),sibling=Path.Combine(folder,"sibling.fix");
            File.WriteAllText(isc,"[INFO]\n"); File.WriteAllText(sibling,"OLDER;1;1;0;0;\n");
            string[] originalPaths=Directory.GetFiles(folder).Order().ToArray();
            var otherBytes=originalPaths.Where(path=>path!=target).ToDictionary(path=>path,File.ReadAllBytes);
            using var host=new MainWindow(settings) {ShowInTaskbar=false,Opacity=0}; host.Show(); host.Project.Open(boundary);
            host.OpenFile(sibling);
            var otherDoc=host.Current; host.ApplyText(otherDoc,otherDoc.Text+"// unsaved edits\n");
            var l=host.L;
            using var handler=new AiracFixtureHandler(File.ReadAllBytes(database)); using var http=new HttpClient(handler);
            using var client=new AiracClient(http,Path.Combine(temp,"airac-ui-cache-"+extension[1..]));
            using var timer=new System.Windows.Forms.Timer {Interval=200}; int stage=0,ticks=0; Exception? error=null; bool imported=false;
            timer.Tick+=(_,_)=>
            {
                var dialog=Application.OpenForms.OfType<DialogWindow>().FirstOrDefault(w=>w.Text==l.T("Import AIRAC within FIR"));
                try
                {
                    Check(dialog!=null,"AIRAC dialog opened");
                    IEnumerable<Control> Descendants(Control parent)=>parent.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Descendants(c)));
                    if(++ticks>180) throw new Exception("AIRAC preview timed out");
                    if(stage==0)
                    {
                        Check(!Descendants(dialog!).Any(c=>c.Text.Contains(AiracClient.DefaultServer)||c.Text==l.T("AIRAC server")),"server address is neither shown nor editable");
                        Check(!Descendants(dialog!).Any(c=>c is CheckedListBox||c.Text==l.T("Import mode")||c.Text==l.T("Output folder")),"multi-file controls are absent");
                        var type=AirInput<ComboBox>(dialog!,"AiracDataType");
                        var path=AirInput<TextBox>(dialog!,"AiracDestination");
                        Check(type.Items.Cast<string>().Any(item=>item.StartsWith(l.T("Upper airways")+" ",StringComparison.Ordinal)),"the list includes data other than points");
                        type.SelectedIndex=Array.FindIndex(type.Items.Cast<string>().ToArray(),item=>item.StartsWith(l.T(caption)+" ",StringComparison.Ordinal));
                        if(runway) Check(type.Text.Contains(".rw, .rwy"),"the runway choice accepts both extensions");
                        path.Text=sibling;
                        var load=Descendants(dialog!).OfType<Button>().Single(b=>b.Text==l.T("Download / preview"));
                        load.PerformClick();
                        Check(AirInput<Label>(dialog!,"AiracTargetError").Visible && handler.Downloads==0,"a mismatched file cannot start the import");
                        path.Text=target;
                        Check(!AirInput<Label>(dialog!,"AiracTargetError").Visible && type.Text.Contains(l.T(caption)),"selecting a matching file keeps the chosen import type");
                        stage=1; Descendants(dialog!).OfType<Button>().Single(b=>b.Text==l.T("Download / preview")).PerformClick(); return;
                    }
                    var preview=Descendants(dialog!).OfType<MapCanvas>().Single();
                    if(!dialog!.Content.Enabled || preview.Scene().Count()<3) return;
                    timer.Stop();
                    if(vor)
                    {
                        Check(preview.BeaconPreview.Count(b=>b.State==BeaconPreviewState.Unchanged)==1 && preview.BeaconPreview.Count(b=>b.State==BeaconPreviewState.Previous)==1 && preview.BeaconPreview.Count(b=>b.State==BeaconPreviewState.Added)==1,"all three comparison groups shown in preview");
                        Check(Descendants(dialog).OfType<Label>().Any(c=>c.Text.Contains(l.T("Unchanged elements"))),"comparison colour legend visible");
                        var viewMode=Descendants(dialog).OfType<ComboBox>().Single(c=>c.Name=="AiracPreviewMode");
                        var toggle=Descendants(dialog).OfType<Button>().Single(c=>c.Name=="AiracSwitchSnapshot");
                        Check(!toggle.Visible,"snapshot toggle hidden in colour mode");
                        viewMode.SelectedIndex=1;
                        Check(toggle.Visible&&toggle.Enabled,"snapshot toggle available after preview");
                        Check(preview.BeaconPreview.Count==2&&preview.BeaconPreview.All(b=>b.State!=BeaconPreviewState.Added),"before includes old and unchanged only");
                        toggle.PerformClick();
                        Check(preview.BeaconPreview.Count==2&&preview.BeaconPreview.All(b=>b.State!=BeaconPreviewState.Previous),"after includes new and unchanged only");
                        toggle.PerformClick();
                        Check(preview.BeaconPreview.Any(b=>b.State==BeaconPreviewState.Previous),"toggle returns to before");
                        viewMode.SelectedIndex=0;
                        Check(preview.BeaconPreview.Count==3&&!toggle.Visible,"colour mode restores full comparison");
                    }
                    Check(Descendants(dialog).OfType<TextBox>().Single(t=>t.ReadOnly&&t.Multiline).Text.Contains(Path.GetFileName(target)+(vor?": 2":": 1")),"preview shows the selected file and its record count");
                    using var bitmap=new Bitmap(dialog.Width,dialog.Height); dialog.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size)); bitmap.Save(Path.Combine(temp,"airac-import-dialog.png"));
                    var button=Descendants(dialog).OfType<Button>().Single(b=>b.Text==l.T("Replace from AIRAC"));
                    Check(dialog.ClientRectangle.Contains(dialog.PointToClient(button.PointToScreen(new Point(5,5)))),"import action remains visible without scrolling");
                    button.PerformClick();
                }
                catch(Exception ex) {error=ex;timer.Stop();dialog?.Close();}
            };
            var replace=typeof(MainWindow).GetMethod("ReplaceAiracFile",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
                .CreateDelegate<Func<AiracImportPlan,string,bool>>(host);
            timer.Start(); Dialogs.ImportAirac(host,l,host.Map,(plan,path)=>
            {
                Check(plan.Files.Single().Category==category && plan.ReplacementPath==target && path==target,"only the previewed category is prepared for the selected file");
                imported=replace(plan,path);
                return imported;
            },client);
            if(error!=null) throw error;
            Check(imported && File.ReadAllText(target).Contains(vor?"VOR;":"TEST;") && Diagnostics.Check(target,File.ReadAllText(target)).Count==0,"selected file receives the correct native data");
            if(runway) Check(AiracBeaconComparison.Read(File.ReadAllText(target),target).Single().Kind=="runways","AIRAC preview and reload read RWY as native runway data");
            Check(Directory.GetFiles(folder).Order().SequenceEqual(originalPaths),"the import creates no new sector files");
            Check(otherBytes.All(pair=>File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)) && otherDoc.Dirty && otherDoc.Text.EndsWith("// unsaved edits\n"),"neighbouring disk files and unsaved editor text are preserved");
        });
        string sample=Path.Combine(Path.GetTempPath(),"airac-editor-import.sqlite"), realFir=@"C:\Aurora\SectorFiles\Include\UWWW\UWWW\uwww.fir";
        string realRoutes=@"C:\Aurora\SectorFiles\Include\UWWW\UWWW\uwww-high.awy";
        if(File.Exists(realRoutes)) Run("AIRAC real UWWW mixed route files exclude airspace graphics",()=>
        {
            var realProject=new SectorProject();
            foreach(string ext in new[]{"fix","vor","ndb"}) realProject.Open(Path.ChangeExtension(realFir,ext));
            var actual=AiracBeaconComparison.Read(Document.ReadText(realRoutes),realRoutes,realProject.References);
            Check(actual.Count>50,"real native routes with L labels retain their segments");
            foreach(string name in new[]{"uwww-high.txt","uwww-low.txt"})
            {
                string file=Path.Combine(Path.GetDirectoryName(realRoutes)!,name);
                if (!File.Exists(file)) { Console.WriteLine("SKIP optional installed AIRAC fixture: " + name); continue; }
                var records=AiracBeaconComparison.Read(Document.ReadText(file),file,realProject.References);
                Check(records.All(r=>!r.Ident.Contains("CTA")&&!r.Ident.Contains("TMA")&&!r.Ident.Contains('<')),"airspace boundaries excluded from "+name);
                Console.WriteLine($"AIRAC comparison {name}: {records.Count} route segments");
            }
            Console.WriteLine($"AIRAC comparison uwww-high.awy: {actual.Count} route segments");
        });
        if(File.Exists(sample)&&File.Exists(realFir)) Run("AIRAC real Samara FIR export validates",()=>
        {
            var area=DangerZoneImport.Read(Document.ReadText(realFir),realFir,fir:true).First();
            var result=AiracImport.Build(new(sample,"261001",2,"sample"),area,new AiracImportOptions(),CancellationToken.None);
            var project=new SectorProject(); project.RefreshSymbols();
            foreach(var file in result.Files) { Check(!Diagnostics.Check(file.Name,file.Content,project).Any(),"real AIRAC output validates "+file.Name); Console.WriteLine($"AIRAC UWWW {file.Name}: {file.Count}"); }
        });
        if(Environment.GetEnvironmentVariable("AIRAC_LIVE_TEST")=="1" && File.Exists(realFir)) Run("AIRAC live proxy download and labelled FIR export",()=>
        {
            using var client=new AiracClient(cache:Path.Combine(temp,"airac-live-cache"));
            var live=Task.Run(()=>client.LoadAsync(AiracClient.DefaultServer,null,CancellationToken.None)).GetAwaiter().GetResult();
            var area=DangerZoneImport.Read(Document.ReadText(realFir),realFir,fir:true).First();
            var result=AiracImport.Build(live,area,new AiracImportOptions(),CancellationToken.None);
            var project=new SectorProject(); project.RefreshSymbols();
            foreach(var file in result.Files) Check(!Diagnostics.Check(file.Name,file.Content,project).Any(),"live labelled output valid "+file.Name);
            Check(!result.Files.Single(f=>f.Category=="airways").Content.Contains("// Text geometry")&&result.Files.Single(f=>f.Category=="airways").Name.EndsWith(".awy"),"native airway records without vector labels");
            var written=AiracImportWriter.Write(result,Path.Combine(temp,"airac-live-export"),false);
            Check(written.Files.All(File.Exists),"live export saved");
            Console.WriteLine("Live AIRAC "+live.Version+" / UWWW: "+string.Join(", ",result.Files.Select(f=>$"{f.Category}={f.Count}")));
        });
    }
}

internal sealed class AiracFixtureHandler(byte[] bytes) : HttpMessageHandler
{
    public int Downloads {get;private set;}
    public bool Corrupt {get;set;}
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(request.RequestUri!.AbsolutePath=="/api/airac")
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(JsonSerializer.Serialize(new { version="261001",schemaVersion=2,bytes=bytes.Length,sha256=Convert.ToHexString(SHA256.HashData(bytes)),downloadUrl="/airac.sqlite" }))});
        Downloads++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {Content=new ByteArrayContent(Corrupt?"bad SQLite"u8.ToArray():bytes)});
    }
}
