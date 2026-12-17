using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    public static void ImportAirac(IWin32Window owner,Localization l,MapCanvas source,Func<AiracImportPlan,string,bool> replaceFile,AiracClient? dataClient=null)
    {
        using var window=new DialogWindow(l,"Import AIRAC within FIR",1120,870);
        var project=new SectorProject(); foreach(var pair in source.Project.Colors) project.Scheme[pair.Key]=pair.Value; project.RefreshSymbols();
        using var preview=new MapCanvas(project,l) { Dock=DockStyle.Fill };
        var previewPane=new Panel { Dock=DockStyle.Right,Width=500,BackColor=Theme.Panel }; previewPane.Controls.Add(preview);
        var body=window.Content.Parent!; body.Controls.Add(previewPane);
        var footer=new FlowLayoutPanel { Dock=DockStyle.Bottom,Height=48,Padding=new Padding(10,5,0,0),WrapContents=false,BackColor=Theme.Panel };
        body.Controls.Add(footer); footer.SendToBack(); window.Content.BringToFront();
        var boundaryPath=window.Choice("FIR boundary file",source.Project.Documents.Keys.Where(p=>Formats.Ext(p)==".fir"),450); boundaryPath.DropDownStyle=ComboBoxStyle.DropDown;
        var boundaryChoice=window.Choice("FIR contour",Array.Empty<string>(),450);
        var boundaryError=new Label { Name="AiracBoundaryError",AutoSize=true,MaximumSize=new Size(450,0),ForeColor=Color.Salmon,Visible=false };
        window.Content.Controls.Add(boundaryError);
        List<AirspaceArea> boundaries=[];
        string? loadedBoundaryPath=null,loadedBoundaryText=null;
        var info=new TextBox { Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BorderStyle=BorderStyle.None,BackColor=Theme.Panel,Width=450,Height=180,ForeColor=Theme.Muted,Text=l.T("Load AIRAC and preview the selected FIR before importing.") };
        info.Dock=DockStyle.Bottom; previewPane.Controls.Add(info); preview.BringToFront();
        var legend=new FlowLayoutPanel { Dock=DockStyle.Top,Height=92,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(8,3,0,0),Visible=false,BackColor=Theme.Panel };
        var comparisonSource=new Label {Width=480,Height=18,AutoEllipsis=true,ForeColor=Theme.Muted}; legend.Controls.Add(comparisonSource);
        var legendLabels=new Dictionary<BeaconPreviewState,Label>();
        foreach(var state in new[]{BeaconPreviewState.Previous,BeaconPreviewState.Added,BeaconPreviewState.Unchanged})
        {
            var label=new Label {AutoSize=true,ForeColor=MapCanvas.BeaconPreviewColor(state),Margin=new Padding(3,1,0,1)};
            legendLabels[state]=label; legend.Controls.Add(label);
        }
        previewPane.Controls.Add(legend); preview.BringToFront();
        AiracImportPlan? prepared=null;
        List<BeaconPreviewPoint> comparison=[];
        ComboBox? comparisonMode=null;
        Button? switchSnapshot=null;
        bool showAfter=false;
        void RefreshComparison()
        {
            bool snapshots=comparisonMode?.SelectedIndex==1;
            preview.BeaconPreview.Clear();
            preview.BeaconPreview.AddRange(comparison.Where(p=>!snapshots||p.State==BeaconPreviewState.Unchanged||p.State==(showAfter?BeaconPreviewState.Added:BeaconPreviewState.Previous)));
            if(switchSnapshot!=null)
            {
                switchSnapshot.Visible=snapshots;
                switchSnapshot.Enabled=prepared!=null;
                switchSnapshot.Text=l.T(showAfter?"After → show before":"Before → show after");
            }
            foreach(var pair in legendLabels) pair.Value.Visible=!snapshots||pair.Key==BeaconPreviewState.Unchanged||pair.Key==(showAfter?BeaconPreviewState.Added:BeaconPreviewState.Previous);
            preview.RefreshScene();
        }
        void Invalidate() { prepared=null; comparison.Clear(); project.Documents.Clear(); preview.BeaconPreview.Clear(); legend.Visible=false; if(switchSnapshot!=null) switchSnapshot.Enabled=false; preview.RefreshScene(); }
        void ClearBoundary()
        {
            Invalidate(); boundaries.Clear(); boundaryChoice.Items.Clear(); boundaryChoice.Enabled=false;
            boundaryError.Visible=false; boundaryError.Text="";
            info.Text=l.T("Load AIRAC and preview the selected FIR before importing.");
            loadedBoundaryPath=loadedBoundaryText=null;
        }
        void ReadBoundary()
        {
            if(string.IsNullOrWhiteSpace(boundaryPath.Text)) { ClearBoundary(); return; }
            try
            {
                string path=Path.GetFullPath(boundaryPath.Text); string text=source.Project.Documents.TryGetValue(path,out var document)?document.Text:Document.ReadText(path);
                if(string.Equals(path,loadedBoundaryPath,StringComparison.OrdinalIgnoreCase) && text==loadedBoundaryText) return;
                ClearBoundary();
                boundaries=DangerZoneImport.Read(text,path,source.Project.References,true);
                loadedBoundaryPath=path; loadedBoundaryText=text;
                boundaryChoice.Items.AddRange(boundaries.Select((b,i)=>$"{i+1}. {b.Name}").ToArray());
                boundaryChoice.Enabled=boundaries.Count>0;
                if(boundaries.Count>0) boundaryChoice.SelectedIndex=0;
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or System.Text.Json.JsonException)
            { ClearBoundary(); boundaryError.Text=l.T(ex.Message); boundaryError.Visible=true; }
        }
        window.Content.Controls.Add(Theme.Button(l,"Choose FIR file…",()=>
        {
            using var picker=new OpenFileDialog { Filter="FIR / ISC / TFL / GeoJSON|*.fir;*.isc;*.tfl;*.geojson;*.json",InitialDirectory=source.Project.Folder };
            if(NativeDialogs.Show(picker,window)==DialogResult.OK) { boundaryPath.Text=picker.FileName; ReadBoundary(); }
        },200));
        var types=AiracImportWriter.FileTypes.ToArray();
        string TypeCaption(AiracFileType type) => l.T(type.Caption)+" ("+string.Join(", ",type.Extensions)+")";
        var dataType=window.Choice("Data to import",new[]{l.T("Choose AIRAC data")}.Concat(types.Select(TypeCaption)),450);
        dataType.Name="AiracDataType";
        AiracFileType? SelectedType() => dataType.SelectedIndex>0?types[dataType.SelectedIndex-1]:null;
        var target=window.Field("File to replace","",450);
        target.Name="AiracDestination";
        if (source.Current?.Path is string currentPath && File.Exists(currentPath) && AiracImportWriter.FileType(currentPath) is {} currentType)
        {
            dataType.SelectedIndex=Array.IndexOf(types,currentType)+1;
            target.Text=currentPath;
        }
        window.Content.Controls.Add(Theme.Button(l,"Choose file to replace…",() =>
        {
            var selected=SelectedType();
            var extensions=selected?.Extensions??types.SelectMany(type=>type.Extensions).ToArray();
            using var picker=new OpenFileDialog
            {
                Filter=(selected==null?l.T("AIRAC sector files"):TypeCaption(selected))+"|"+string.Join(';',extensions.Select(ext=>"*"+ext)),
                InitialDirectory=source.Project.Folder,Title=l.T("Choose file to replace…")
            };
            if(NativeDialogs.Show(picker,window)==DialogResult.OK) target.Text=picker.FileName;
        },220));
        var targetError=new Label { Name="AiracTargetError",AutoSize=true,MaximumSize=new Size(450,0),ForeColor=Color.Salmon,Visible=false };
        window.Content.Controls.Add(targetError);
        string? TypeError()
        {
            var selected=SelectedType();
            if(selected==null || string.IsNullOrWhiteSpace(target.Text) || AiracImportWriter.FileType(target.Text.Trim())==selected) return null;
            return string.Format(l.T("Choose a file with one of these extensions: {0}"),string.Join(", ",selected.Extensions));
        }
        void UpdateTargetError()
        {
            targetError.Text=TypeError()??"";
            targetError.Visible=targetError.Text.Length>0;
        }
        window.Content.Controls.Add(new Label
        {
            Text=l.T("AIRAC replaces the contents of the selected file without a backup."),
            Width=450,Height=48,ForeColor=Theme.Muted
        });
        comparisonMode=window.Choice("Preview mode",[l.T("Color comparison"),l.T("Before / after")],450);
        comparisonMode.Name="AiracPreviewMode";
        switchSnapshot=Theme.Button(l,"Before → show after",()=> { showAfter=!showAfter; RefreshComparison(); },300);
        switchSnapshot.Name="AiracSwitchSnapshot";
        window.Content.Controls.Add(switchSnapshot);
        comparisonMode.SelectedIndexChanged+=(_,_)=>RefreshComparison();
        RefreshComparison();
        using var cancellation=new CancellationTokenSource(); var token=cancellation.Token;
        using var client=dataClient??new AiracClient(); window.FormClosing+=(_,_)=>cancellation.Cancel();
        bool busy=false;
        Button? load=null,commit=null;
        async Task<bool> Prepare()
        {
            if(busy) return false;
            if(prepared!=null) return true;
            bool loadingAirac=false;
            try
            {
                if(boundaryChoice.SelectedIndex<0||boundaries.Count==0)
                {
                    info.Text=boundaryError.Text.Length>0?boundaryError.Text:l.T("Select a closed FIR boundary first.");
                    return false;
                }
                if(!File.Exists(target.Text.Trim())) throw new IOException("Select an existing file to replace.");
                string destination=Path.GetFullPath(target.Text.Trim());
                if(SelectedType() is not {} selected) throw new FormatException("Choose which AIRAC data to import.");
                if(TypeError() is string error) throw new FormatException(error);
                string category=selected.Category;
                var options=new AiracImportOptions(
                    Fixes:category=="fixes",Vor:category=="vor",Ndb:category=="ndb",Airports:category=="airports",
                    Runways:category=="runways",Gates:category=="gates",Airways:category is "airways" or "airways_high" or "airways_low",
                    AirwayFormat:category switch { "airways_high"=>AirwayExportMode.HighOnly, "airways_low"=>AirwayExportMode.LowOnly, _=>AirwayExportMode.Combined });
                var boundary=boundaries[boundaryChoice.SelectedIndex];
                busy=true; window.Content.Enabled=false; load!.Enabled=commit!.Enabled=false; window.UseWaitCursor=true;
                loadingAirac=true;
                var progress=new Progress<string>(s=> { if(!window.IsDisposed&&busy&&loadingAirac) info.Text=l.T(s); });
                var database=await client.LoadAsync(AiracClient.DefaultServer,progress,token);
                token.ThrowIfCancellationRequested(); info.Text=l.T("Filtering AIRAC data within the FIR…");
                var plan=await Task.Run(()=>AiracImport.Build(database,boundary,options,token),token); token.ThrowIfCancellationRequested();
                loadingAirac=false;
                prepared=AiracImportWriter.PrepareReplacement(plan,destination);
                project.Documents.Clear();
                comparison=AiracBeaconComparison.Build(prepared,source.Project,boundary,mode:2,destination);
                RefreshComparison();
                preview.ComparisonLabels=true;
                legend.Visible=prepared.Files.Count>0;
                comparisonSource.Text=l.T("Comparison:")+" "+Path.GetFileName(destination);
                foreach(var state in legendLabels.Keys)
                {
                    string title=state switch {BeaconPreviewState.Previous=>"Previous elements",BeaconPreviewState.Added=>"New elements",_=>"Unchanged elements"};
                    string symbol=state switch {BeaconPreviewState.Previous=>"□",BeaconPreviewState.Added=>"●",_=>"◆"};
                    legendLabels[state].Text=symbol+" "+l.T(title)+": "+comparison.Count(b=>b.State==state);
                }
                string border=string.Concat(boundary.Rings.Select(r=>Geometry.Serialize(r,false,"DANGER",true)));
                project.Documents["boundary.geo"]=new Document { Text=border,GeometryText=border,Geometry=Geometry.Parse(border,"boundary.geo") };
                preview.Fit();
                info.Lines=["AIRAC "+prepared.Version,..prepared.Files.Select(f=>$"{Path.GetFileName(destination)}: {f.Count}"),..prepared.Warnings.Select(l.T)];
                return true;
            }
            catch(OperationCanceledException) { if(!window.IsDisposed&&!token.IsCancellationRequested) { Invalidate(); info.Text=l.T("Failed to load AIRAC."); } return false; }
            catch(Exception ex) when(loadingAirac || ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or HttpRequestException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
            { if(!window.IsDisposed) { Invalidate(); info.Text=l.T(loadingAirac?"Failed to load AIRAC.":ex.Message); } return false; }
            finally { busy=false; if(!window.IsDisposed) { window.Content.Enabled=true; load!.Enabled=commit!.Enabled=true; window.UseWaitCursor=false; } }
        }
        load=Theme.Button(l,"Download / preview",async()=> { Invalidate(); await Prepare(); },210);
        commit=Theme.Button(l,"Replace from AIRAC",async()=>
        {
            if(await Prepare()&&!window.IsDisposed)
                try
                {
                    if(prepared is { ReplacementPath: {} path } plan && replaceFile(plan,path)) window.Close();
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or AggregateException) { Error(window,l,ex.Message); }
        },190);
        var cancel=Theme.Button(l,"Cancel",()=>window.Close(),100);
        footer.Controls.Add(load); footer.Controls.Add(commit); footer.Controls.Add(cancel); window.AcceptButton=commit; window.CancelButton=cancel;
        boundaryPath.SelectedIndexChanged+=(_,_)=>ReadBoundary(); boundaryPath.Validated+=(_,_)=>ReadBoundary();
        boundaryChoice.SelectedIndexChanged+=(_,_)=>Invalidate();
        void ResetTargetPreview()
        {
            Invalidate();
            UpdateTargetError();
            info.Text=l.T("Load AIRAC and preview the selected FIR before importing.");
        }
        dataType.SelectedIndexChanged+=(_,_)=>ResetTargetPreview();
        target.TextChanged+=(_,_)=>
        {
            if(SelectedType()==null && AiracImportWriter.FileType(target.Text.Trim()) is {} type)
                dataType.SelectedIndex=Array.IndexOf(types,type)+1;
            ResetTargetPreview();
        };
        UpdateTargetError();
        window.Shown+=(_,_)=>ReadBoundary(); window.ShowDialog(owner);
    }
}
