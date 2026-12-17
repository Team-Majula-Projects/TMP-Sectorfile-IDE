using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    public static void PointEditor(IWin32Window owner,Localization l,MapCanvas source,GeoPoint position,NativePoint? original,Action<string,string> apply)
    {
        using var window = new DialogWindow(l,original == null ? "Add named point" : "Edit point…",510,730);
        string[] formats = [".fix",".vfi",".vor",".ndb",".gts",".txi",".apt",".ap",".elev"];
        string ext = original?.Format ?? Formats.Ext(source.Current?.Path);
        if (!formats.Contains(ext)) ext = ".fix";
        var format = window.Choice("Point format",formats.Select(value => value[1..].ToUpperInvariant()),435); format.Name = "point-Format"; format.SelectedItem = ext[1..].ToUpperInvariant(); format.Enabled = original == null;
        var name = window.Field("Point name",original?.Name ?? "",435); name.Name = "point-Name";
        var nameLabel = window.Content.Controls[window.Content.Controls.GetChildIndex(name) - 1];
        var coordinates = window.Field("Position (latitude; longitude)",position.Lat.ToString("G15",Coordinates.Invariant) + ";" + position.Lon.ToString("G15",Coordinates.Invariant),435); coordinates.Name = "point-Position";
        var additional = new FlowLayoutPanel { AutoSize = true,FlowDirection = FlowDirection.TopDown,WrapContents = false,Margin = Padding.Empty };
        window.Content.Controls.Add(additional);
        var fields = new Dictionary<int,TextBox>(); NativePoint point = original ?? NativePoint.Create(ext,position);
        void Populate()
        {
            foreach (Control child in additional.Controls.Cast<Control>().ToArray()) child.Dispose(); fields.Clear();
            ext = "." + format.Text.ToLowerInvariant(); point = original ?? NativePoint.Create(ext,position);
            nameLabel.Text = l.T(ext is ".apt" or ".ap" ? "ICAO:" : "Point name");
            var hint = FormatHelp.Get("point" + ext,"",1,0); var values = point.Fields;
            int count = Math.Max(values.Length,hint?.Fields.Count ?? 0);
            for (int i = 1; i < count; i++)
            {
                if (i == point.CoordinateField || i == point.CoordinateField + 1) continue;
                string label = hint != null && i < hint.Fields.Count ? l.Preferences.Language == "ru" ? hint.Fields[i].Russian : hint.Fields[i].English : l.T("Field") + " " + (i + 1);
                additional.Controls.Add(new Label { Text = label,AutoSize = true,ForeColor = Theme.Text,Margin = new Padding(3,8,3,3) });
                var input = new TextBox { Name = "point-Field-" + i,Text = values.ElementAtOrDefault(i)?.Trim() ?? "",Width = 435,BackColor = Theme.Background,ForeColor = Theme.Text,BorderStyle = BorderStyle.FixedSingle };
                fields[i] = input; additional.Controls.Add(input);
            }
        }
        format.SelectedIndexChanged += (_,_) => Populate(); Populate();
        var error = new Label { Name = "point-Error",ForeColor = Color.Salmon,Width = 435,Height = 44 }; window.Content.Controls.Add(error);
        window.Buttons(() =>
        {
            try
            {
                var pairs = ParseFigurePath(coordinates.Text,source.Project.References);
                if (pairs.Count != 1) throw new FormatException("Enter one coordinate pair.");
                if (ext is ".vor" or ".ndb")
                {
                    bool channelOnly = ext == ".vor" && fields.GetValueOrDefault(5)?.Text.Trim() == "3" && !string.IsNullOrWhiteSpace(fields.GetValueOrDefault(6)?.Text);
                    if (!channelOnly && (!double.TryParse(fields[1].Text.Replace(',','.'),Coordinates.Invariant,out double frequency) || !double.IsFinite(frequency) || frequency <= 0)) throw new FormatException("Enter a positive frequency.");
                }
                if (ext is ".gts" or ".txi" && (fields[1].Text.Trim().Length != 4 || !fields[1].Text.Trim().All(char.IsAsciiLetterOrDigit))) throw new FormatException("ICAO must contain four Latin letters or digits.");
                string row = point.Update(name.Text,pairs[0],fields.ToDictionary(pair => pair.Key,pair => pair.Value.Text));
                var problems = Diagnostics.Check("point" + ext,row,source.Project).Where(problem => !problem.Warning).ToArray();
                if (problems.Length > 0) throw new FormatException(problems[0].Message);
                apply(row,ext); window.Close();
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException or OverflowException) { error.Text = l.T(ex.Message); }
        });
        var buttons = window.Content.Controls[window.Content.Controls.Count - 1]; buttons.Dock = DockStyle.Bottom; buttons.AutoSize = false; buttons.Height = 52; buttons.Padding = new Padding(12,5,0,0);
        window.Content.Parent!.Controls.Add(buttons); window.Content.BringToFront(); window.ShowDialog(owner);
    }
}
