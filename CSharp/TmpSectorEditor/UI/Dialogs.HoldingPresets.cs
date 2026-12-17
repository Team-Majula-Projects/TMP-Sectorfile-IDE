using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    static NumericUpDown HoldingArrowCount(DialogWindow window,int count)
    {
        window.Content.Controls.Add(Theme.Label(window.L,"Direction arrows (0–2)"));
        var input = new NumericUpDown { Name = "parameter-ArrowCount",Minimum = 0,Maximum = 2,Value = Math.Clamp(count,0,2),Width = 160,BackColor = Theme.Background,ForeColor = Theme.Text };
        window.Content.Controls.Add(input); return input;
    }
    static void HoldingPresetControls(DialogWindow window,Localization l,TextBox radius,TextBox leg,Func<double> unitFactor,Control before)
    {
        if (radius.Name.Length == 0) radius.Name = "parameter-Radius";
        if (leg.Name.Length == 0) leg.Name = "parameter-Leg";
        var row = new FlowLayoutPanel { AutoSize = true,WrapContents = false,Margin = Padding.Empty };
        var column = new FlowLayoutPanel { AutoSize = true,FlowDirection = FlowDirection.TopDown,WrapContents = false,Margin = Padding.Empty };
        var label = Theme.Label(l,"Holding shape");
        var shape = Theme.Combo([l.T("Orbit (circle)"),l.T("Holding area (racetrack)")],260); shape.Name = "parameter-HoldingShape"; shape.AccessibleName = l.T("Holding shape");
        column.Controls.Add(label); column.Controls.Add(shape); row.Controls.Add(column);
        bool synchronizing = false;
        void ApplyDefaults()
        {
            synchronizing = true;
            try
            {
                double factor = unitFactor();
                radius.Text = (Figures.DefaultHoldingRadius / factor).ToString("G12",Coordinates.Invariant);
                leg.Text = (shape.SelectedIndex == 0 ? 0 : Figures.DefaultHoldingLeg / factor).ToString("G12",Coordinates.Invariant);
                leg.Enabled = shape.SelectedIndex != 0;
            }
            finally { synchronizing = false; }
        }
        var reset = Theme.Button(l,"Default dimensions",ApplyDefaults,160); reset.Name = "parameter-HoldingDefaults"; reset.Margin = new Padding(6,25,0,0); row.Controls.Add(reset);
        void InferShape()
        {
            if (synchronizing || !double.TryParse(leg.Text.Replace(',','.'),Coordinates.Invariant,out double value) || !double.IsFinite(value) || value < 0) return;
            synchronizing = true;
            try { shape.SelectedIndex = value == 0 ? 0 : 1; leg.Enabled = value != 0; }
            finally { synchronizing = false; }
        }
        // Opening an existing custom-sized holding only infers its shape.
        // Defaults are applied exclusively on an explicit selection/reset.
        InferShape();
        shape.SelectedIndexChanged += (_,_) => { if (!synchronizing) ApplyDefaults(); };
        leg.TextChanged += (_,_) => InferShape();
        int index = window.Content.Controls.GetChildIndex(before);
        if (index > 0 && window.Content.Controls[index - 1] is Label) index--;
        var group = new FlowLayoutPanel { AutoSize = true,FlowDirection = FlowDirection.TopDown,WrapContents = false,Margin = Padding.Empty };
        group.Controls.Add(row); group.Controls.Add(new Label { Text = l.T("Defaults: radius 1 NM; orbit leg 0; holding leg 4 NM."),ForeColor = Theme.Muted,Width = 435,Height = 38 });
        window.Content.Controls.Add(group); window.Content.Controls.SetChildIndex(group,index);
    }
}
