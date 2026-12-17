using System.Drawing.Drawing2D;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    public static int? DashCount(IWin32Window? owner, Localization l, int initial, Action<int>? preview = null, bool rectangle = false, Action<int>? validate = null)
    {
        using var window = new DialogWindow(l,rectangle ? "Dashed rectangle" : "Dashed circle",450,410);
        window.Content.Controls.Add(Theme.Label(l,"Number of dashes"));
        var number = new NumericUpDown { Minimum = 1, Maximum = Figures.MaximumDashCount, Value = Math.Clamp(initial,1,Figures.MaximumDashCount), Width = 130, BackColor = Theme.Background, ForeColor = Theme.Text, Margin = new Padding(3) };
        var slider = new TrackBar { Minimum = 1, Maximum = Math.Max(200,(int)number.Value), Value = (int)number.Value, Width = 390, SmallChange = 1, LargeChange = 10, TickStyle = TickStyle.None, BackColor = Theme.Panel };
        using var sample = new DashFigurePreview(rectangle) { Count = (int)number.Value, Width = 390, Height = 165, Margin = new Padding(3) };
        window.Content.Controls.Add(number); window.Content.Controls.Add(slider); window.Content.Controls.Add(sample);
        bool changing = false;
        void Changed(int value)
        {
            if (changing) return; changing = true;
            try { number.Value = value; if (value > slider.Maximum) slider.Maximum = Math.Min(Figures.MaximumDashCount,(int)Math.Ceiling(value / 100d) * 100); slider.Value = value; sample.Count = value; sample.Invalidate(); preview?.Invoke(value); }
            finally { changing = false; }
        }
        number.ValueChanged += (_,_) => Changed((int)number.Value); slider.ValueChanged += (_,_) => Changed(slider.Value);
        int? result = null; window.Buttons(() =>
        {
            if (!int.TryParse(number.Text,out int value) || value < 1 || value > Figures.MaximumDashCount) { Error(window,l,"Dash count must be between 1 and 1000."); return; }
            try { validate?.Invoke(value); }
            catch (Exception error) when (error is FormatException or InvalidOperationException) { Error(window,l,error.Message); return; }
            result = value; window.Close();
        },"Draw");
        window.Shown += (_,_) => { number.Focus(); number.Select(0,number.Text.Length); };
        window.ShowDialog(owner); return result;
    }
    sealed class DashFigurePreview(bool rectangle) : Control
    {
        public int Count = 24;
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Background); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var outline = rectangle ? Figures.Rectangle(new(0,0),220,100) : Figures.Circle(new(0,0),100);
            double left = outline.Min(point => point.Lon), top = outline.Max(point => point.Lat), width = outline.Max(point => point.Lon) - left, height = top - outline.Min(point => point.Lat);
            double scale = Math.Min((ClientSize.Width - 28) / width,(ClientSize.Height - 28) / height);
            PointF Screen(GeoPoint point) => new((float)((point.Lon - left) * scale + (ClientSize.Width - width * scale) / 2),(float)((top - point.Lat) * scale + (ClientSize.Height - height * scale) / 2));
            using var pen = new Pen(Theme.Brand,2);
            foreach (var dash in Figures.CountedDashes(outline,Count)) e.Graphics.DrawLines(pen,dash.Select(Screen).ToArray());
        }
    }
}
