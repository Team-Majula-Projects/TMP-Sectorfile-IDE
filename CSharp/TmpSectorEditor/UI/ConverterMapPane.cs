using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed class ConverterMapPane : Panel
{
    public MapCanvas Map { get; }
    readonly Localization l;
    readonly ComboBox background, satellite;
    readonly IconButton connection, reload;
    readonly Label state;
    readonly ToolTip hints = new();
    bool hasResult;
    public ConverterMapPane(SectorProject project,Localization l,HttpClient? tileHttp = null)
    {
        this.l = l; Dock = DockStyle.Fill; BackColor = Theme.Panel;
        Map = new(project,l,tileHttp) { Editing = false, ShowVertices = true };
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, BackColor = Theme.Panel, Padding = new Padding(3) };
        background = Theme.Combo([l.T("Satellite imagery"),"Little Navmap"],165); background.Name = "converter-background"; background.AccessibleName = l.T("Preview background");
        satellite = Theme.Combo(TileLayer.Providers,90); satellite.Name = "converter-satellite-provider"; satellite.AccessibleName = l.T("Satellite provider");
        connection = new IconButton("settings") { Name = "converter-map-connection" }; reload = new IconButton("refresh") { Name = "converter-map-reload" };
        state = new Label { Name = "converter-map-status", Dock = DockStyle.Bottom, ForeColor = Theme.Muted, BackColor = Theme.Panel, Padding = new Padding(8,4,8,4), Height = 44 };
        toolbar.Controls.Add(background); toolbar.Controls.Add(satellite); toolbar.Controls.Add(connection); toolbar.Controls.Add(reload);
        Controls.Add(Map); Controls.Add(state); Controls.Add(toolbar);
        background.SelectedIndex = l.Preferences.ConverterBackground == TileLayer.LittleNavmapProvider ? 1 : 0; satellite.SelectedItem = l.Preferences.ConverterSatelliteProvider;
        hints.SetToolTip(background,l.T("Preview background")); hints.SetToolTip(satellite,l.T("Satellite provider")); hints.SetToolTip(connection,l.T("Little Navmap connection")); hints.SetToolTip(reload,l.T("Reload map"));
        background.SelectedIndexChanged += (_,_) => { ApplyBackground(); SaveBackground(); };
        satellite.SelectedIndexChanged += (_,_) => { ApplyBackground(); SaveBackground(); };
        connection.Click += (_,_) => ConfigureConnection(); reload.Click += (_,_) => { Map.Tiles.Reload(); Map.RefreshScene(); UpdateState(); };
        Map.Tiles.Updated += UpdateState; Resize += (_,_) => SizeState(); ApplyBackground();
    }
    public void SetHasResult(bool value) { hasResult = value; ApplyBackground(); }
    void ApplyBackground()
    {
        bool little = background.SelectedIndex == 1;
        satellite.Visible = !little; connection.Visible = little; reload.Enabled = hasResult;
        Map.Tiles.LittleNavmapAddress = l.Preferences.LittleNavmapAddress;
        Map.ChangeProvider(little ? TileLayer.LittleNavmapProvider : satellite.SelectedItem as string ?? "Google");
        Map.Satellite = hasResult; UpdateState();
    }
    void SaveBackground()
    {
        l.Preferences.ConverterBackground = background.SelectedIndex == 1 ? TileLayer.LittleNavmapProvider : "Satellite";
        l.Preferences.ConverterSatelliteProvider = satellite.SelectedItem as string ?? "Google"; l.Preferences.Save();
    }
    void UpdateState()
    {
        state.Text = !hasResult ? l.T("Convert coordinates to see their position on the map.") :
            Map.Tiles.HasVisibleFailures && !Map.Tiles.HasVisibleTiles ? l.T(background.SelectedIndex == 1 ? "Little Navmap is unavailable. In Little Navmap, enable Tools → Run Web Server and check the server address." : "Satellite imagery is unavailable. Check your connection or choose another provider.") :
            Map.Tiles.HasVisibleTiles ? "" : l.T("Loading map…");
        state.Visible = state.Text.Length > 0; SizeState();
    }
    void SizeState()
    {
        if (state == null || !state.Visible) return;
        int height = Math.Clamp(TextRenderer.MeasureText(state.Text,state.Font,new Size(Math.Max(100,ClientSize.Width - 16),1000),TextFormatFlags.WordBreak).Height + 12,30,100);
        if (state.Height != height) state.Height = height;
    }
    void ConfigureConnection()
    {
        using var window = new DialogWindow(l,"Little Navmap connection",520,260);
        var address = window.Field("Little Navmap server address:",l.Preferences.LittleNavmapAddress,460);
        window.Content.Controls.Add(new Label { Text = l.T("In Little Navmap, enable Tools → Run Web Server."), ForeColor = Theme.Muted, Width = 460, Height = 42 });
        window.Buttons(() =>
        {
            try
            {
                l.Preferences.LittleNavmapAddress = TileLayer.NormalizeLittleNavmapAddress(address.Text); l.Preferences.Save();
                Map.Tiles.LittleNavmapAddress = l.Preferences.LittleNavmapAddress; Map.Tiles.Reload(); Map.RefreshScene(); UpdateState(); window.Close();
            }
            catch (FormatException error) { Dialogs.Error(window,l,error.Message); }
        });
        window.ShowDialog(FindForm());
    }
    protected override void Dispose(bool disposing) { if (disposing) hints.Dispose(); base.Dispose(disposing); }
}
