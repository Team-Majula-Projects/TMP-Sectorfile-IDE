using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunCoordinateHighlightTests(string temp)
    {
        Run("coordinate highlighting colours complete runway coordinates after numeric metadata",() =>
        {
            string[] rows = [
                "UWWW;05;23;477;412;049;229;N053.29.54.332;E050.08.05.874;N053.30.33.742;E050.10.07.132;",
                "UWKD;11;29;0;0;112;292;N055.37.01.350;E049.15.03.340;N055.35.52.829;E049.18.00.060;",
                "UWLL;02;20;0;0;020;200;N054.15.33.500;E048.12.50.152;N054.16.58.341;E048.14.21.322;",
                "UWKE;03;21;0;0;033;213;N055.33.25.139;E052.04.40.829;N055.34.26.230;E052.06.25.261;"
            ];
            Check(!Coordinates.Pairs(rows[1]).Any(vertex => vertex.Literal.StartsWith("N055")),"fixture exercises the reported missing prefix");
            string text = "[RUNWAY]\n" + string.Join('\n',rows) + "\n[GEO]\n// N055.30.00.000;E037.30.00.000;\n";
            string path = Path.Combine(temp,"coordinate-highlight.isc"),settings = Path.Combine(temp,"coordinate-highlight.json");
            File.WriteAllText(path,text); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path);
            typeof(MainWindow).GetMethod("HighlightVisible",BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main,null);
            foreach (string row in rows)
            {
                var spans = Coordinates.ComponentSpans(row).ToArray(); Check(spans.Length == 4,"four explicit runway components recognized independently");
                int start = text.IndexOf(row,StringComparison.Ordinal);
                for (int index = 0; index < spans.Length; index++)
                {
                    var span = spans[index];
                    main.Editor.Select(start + span.Column,span.Length);
                    var expected = index < 2 ? Theme.Number : Theme.RunwaySecondThreshold;
                    Check(main.Editor.SelectionColor.ToArgb() == expected.ToArgb(),"whole coordinate including hemisphere and leading zeros has its threshold colour: " + row.Substring(span.Column,span.Length));
                }
                main.Editor.Select(start,4); Check(main.Editor.SelectionColor.ToArgb() == Theme.Text.ToArgb(),"airport identifiers keep normal colour");
            }
            main.Editor.Select(text.LastIndexOf("N055",StringComparison.Ordinal),15); Check(main.Editor.SelectionColor.ToArgb() == Theme.Comment.ToArgb(),"comments retain their styling");
            Check(!Coordinates.ComponentSpans("N055.61.00.000;").Any(),"invalid component is not treated as valid");
            Check(!Coordinates.ComponentSpans("WEST;NORTH;RUNWAY;").Any(),"names are not coordinate components");
            Check(main.Current.Text == text && !main.Current.Dirty,"highlighting does not edit data");
        });
        Run("coordinate highlighting distinguishes runway field groups in RW RWY and inline ISC",() =>
        {
            const string row = "SS63;13L;31R;884;879;132;312;N054.01.07.010;E048.18.07.710;N054.00.46.660;E048.18.32.800;";
            const string other = "55.5;37.5;55.6;37.6;#36BCD2;";
            string settings = Path.Combine(temp,"runway-field-colours.json");
            new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0, ShowInTaskbar = false }; main.Show();
            foreach (string extension in new[]{".rw",".rwy",".isc"})
            {
                string path = Path.Combine(temp,"runway-field-colours"+extension);
                string text = (extension == ".isc" ? "[RUNWAY]\n" : "") + "// AIRAC 261001 · UWWW FIR\n" + row + " // 13L\n";
                if (extension != ".rw") text += (extension == ".isc" ? "[GEO]\n" : "") + other + "\n";
                File.WriteAllText(path,text);
                main.OpenFile(path);
                typeof(MainWindow).GetMethod("HighlightVisible",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,null);
                void ExpectColour(int offset,int length,Color color)
                {
                    main.Editor.Select(offset,length);
                    Check(main.Editor.SelectionColor.ToArgb()==color.ToArgb(),extension+": "+text.Substring(offset,length)+" uses "+color);
                }
                Color[] expected = [Theme.Text,Theme.RunwayDesignator,Theme.RunwayDesignator,
                    Theme.RunwayElevation,Theme.RunwayElevation,Theme.RunwayHeading,Theme.RunwayHeading,
                    Theme.Number,Theme.Number,Theme.RunwaySecondThreshold,Theme.RunwaySecondThreshold];
                Check(expected.Distinct().Count()==6,"the identifier, designators, elevations, headings and two thresholds have distinct colours");
                int start=text.IndexOf(row,StringComparison.Ordinal);
                int index=0;
                foreach (string field in row.Split(';').Where(field=>field.Length>0))
                {
                    ExpectColour(start,field.Length,expected[index++]);
                    start+=field.Length;
                    ExpectColour(start++,1,Theme.Text);
                }
                ExpectColour(text.LastIndexOf("13L",StringComparison.Ordinal),3,Theme.Comment);
                if (extension != ".rw") ExpectColour(text.IndexOf("#36BCD2",StringComparison.Ordinal),7,Color.FromArgb(54,188,210));
                Check(!main.Current.Dirty && File.ReadAllText(path)==text,"highlighting preserves the source text");
            }
        });
        Run("sector field highlighting distinguishes categories in points lines polygons routes and ISC",() =>
        {
            string settings = Path.Combine(temp,"semantic-sector-colors.json");
            new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0, ShowInTaskbar = false }; main.Show();
            var highlight = typeof(MainWindow).GetMethod("HighlightVisible",BindingFlags.NonPublic|BindingFlags.Instance)!;
            void Colors(string extension,string content,params (string Token,Color Color)[] checks)
            {
                string path=Path.Combine(temp,"semantic-sector-colors"+extension);
                File.WriteAllText(path,content);
                Check(main.OpenFile(path),"opened sector syntax sample "+extension);
                highlight.Invoke(main,null);
                foreach (var (token,color) in checks)
                {
                    int start=content.IndexOf(token,StringComparison.Ordinal);
                    Check(start>=0,"test token occurs in the sample");
                    main.Editor.Select(start,token.Length);
                    Check(main.Editor.SelectionColor.ToArgb()==color.ToArgb(),extension+": "+token+" has the expected field colour");
                }
                Check(!main.Current.Dirty && File.ReadAllText(path)==content,"formatting preserves file contents");
            }
            Colors(".vor","BEACON;113.450;N055.30.00.000;E037.30.00.000;2;\n",
                ("BEACON",Theme.Text),("113.450",Theme.SyntaxFrequency),("N055.30.00.000",Theme.Number));
            Colors(".apt","TEST;475;3000;55.5;37.5;Test Airport 2;2;\n",
                ("475",Theme.RunwayElevation),("3000",Theme.RunwayElevation),("55.5",Theme.Number),("Test Airport 2",Theme.String));
            Colors(".geo","55.5;37.5;55.6;37.6;#36BCD2;\n",
                ("55.5",Theme.Number),("55.6",Theme.RunwaySecondThreshold),("#36BCD2",Color.FromArgb(54,188,210)));
            Colors(".tfl","STATIC;<APRON>;1;#36BCD2;\n55.5;37.5;\n55.6;37.6;\n56.0;38.0;\n",
                ("STATIC",Theme.Keyword),("<APRON>",Theme.String),("#36BCD2",Color.FromArgb(54,188,210)),("55.5",Theme.Number));
            Colors(".sid","TEST;13L;DEPART;55.5;37.5;0;;0;\n55.6;37.6;LABEL 7;\n",
                ("13L",Theme.RunwayDesignator),("DEPART",Theme.Text),("55.6",Theme.Number),("LABEL 7",Theme.String));
            Colors(".fir","T;AREA 7;55.5;37.5;\nT;55.6;37.6;\n",
                ("T",Theme.Keyword),("AREA 7",Theme.Text),("55.5",Theme.Number),("55.6",Theme.Number));
            Colors(".isc","[INFO]\n55.5\n37.5\n60\n40\n12.0\nMYFOLDER;\n[DEFINE]\nBLUE;#36BCD2;\n[ATC]\nTEST_TWR;120.200;\n[FIXES]\nNAMED;56.5;38.5;1;0;\n",
                ("55.5",Theme.Number),("12.0",Theme.RunwayHeading),("MYFOLDER",Theme.String),("[ATC]",Theme.Keyword),
                ("120.200",Theme.SyntaxFrequency),("56.5",Theme.Number),("#36BCD2",Color.FromArgb(54,188,210)));
        });
    }
}
