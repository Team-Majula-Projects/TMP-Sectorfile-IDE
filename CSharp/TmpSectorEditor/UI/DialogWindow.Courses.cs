using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class DialogWindow
{
    ErrorProvider? courseErrors;
    public Button? ReverseCourseButton(Control field) => courseButtons.GetValueOrDefault(field);
    readonly Dictionary<Control,Button> courseButtons = [];
    void AddReverseCourse(TextBox field,string label)
    {
        // Absolute directions only: variation, bank and relative rotations are
        // different quantities even though their fields also contain degrees.
        if (label is not ("Outbound magnetic track (°)" or "Direction (° true)" or "Rotation (°):" or "Start bearing (°):" or "End bearing (°):")) return;
        if (courseErrors == null)
        {
            courseErrors = new ErrorProvider(this) { BlinkStyle = ErrorBlinkStyle.NeverBlink };
            Disposed += (_,_) => courseErrors.Dispose();
        }
        var reverse = Theme.Button(L,"Reverse course",() =>
        {
            if (!field.Enabled || field.ReadOnly) return;
            if (!double.TryParse(field.Text.Replace(',','.'),Coordinates.Invariant,out double value) || !double.IsFinite(value))
            {
                courseErrors.SetError(field,L.T("Enter a finite course in degrees.")); field.Focus(); field.SelectAll(); return;
            }
            double result = (value % 360 + 180) % 360; if (result < 0) result += 360;
            courseErrors.SetError(field,""); field.SelectAll(); field.SelectedText = result.ToString("G15",Coordinates.Invariant); field.Focus(); field.SelectAll();
        },160);
        reverse.Name = "reverse-course"; reverse.AccessibleName = L.T("Reverse course") + ": " + L.T(label); reverse.Margin = new Padding(3,0,3,6);
        courseButtons[field] = reverse; Content.Controls.Add(reverse);
        void State() { reverse.Visible = field.Visible; reverse.Enabled = field.Enabled && !field.ReadOnly; }
        field.VisibleChanged += (_,_) => State(); field.EnabledChanged += (_,_) => State(); field.ReadOnlyChanged += (_,_) => State();
        field.TextChanged += (_,_) => courseErrors.SetError(field,"");
        State();
    }
}
