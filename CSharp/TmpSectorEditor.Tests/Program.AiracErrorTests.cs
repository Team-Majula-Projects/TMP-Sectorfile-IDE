using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunAiracErrorTests(string temp)
    {
        Run("AIRAC FIR contour list keeps closed boundaries beside open sector tracks",() =>
        {
            string mixed = Path.Combine(temp,"mixed-boundaries.fir"), open = Path.Combine(temp,"open-boundary.fir");
            const string openTrack = "T;ADJACENT ACC;1;1;\nT;ADJACENT ACC;2;1;\nT;ADJACENT ACC;2;2;\n";
            File.WriteAllText(open,openTrack);
            File.WriteAllText(mixed,openTrack + "T;UWWW FIR;0;0;\nT;UWWW FIR;0;4;\nT;UWWW FIR;4;4;\nT;UWWW FIR;4;0;\nT;UWWW FIR;0;0;\n\n"
                + openTrack.Replace("ADJACENT ACC","OTHER ACC",StringComparison.Ordinal));
            const string message = "FIR boundary must be closed. Select a complete FIR contour.";
            var parsed = DangerZoneImport.Read(Document.ReadText(mixed),mixed,fir:true).Single();
            Check(parsed.Name == "UWWW FIR" && parsed.Rings.Single().Count == 4,"only the actual closed track becomes a contour");
            Check(DangerZoneImport.Contains(parsed,new GeoPoint(2,2)),"the selected contour is usable for spatial filtering");
            string? actualFile = Environment.GetEnvironmentVariable("TMP_SECTOR_TEST_FIR");
            if (!string.IsNullOrEmpty(actualFile))
            {
                var actual = DangerZoneImport.Read(Document.ReadText(actualFile),actualFile,fir:true);
                var samara = actual.Single(area => area.Name == "UWWW FIR");
                Check(samara.Rings.Single().Count > 900,"the reported UWWW file yields its complete FIR contour");
                Console.WriteLine($"UWWW FIR from selected file: {samara.Rings.Single().Count} vertices, {actual.Count} closed contours");
                mixed = actualFile;
            }
            var project = new SectorProject(); project.Open(mixed); project.Open(open);
            var l = new Localization(new Preferences(Path.Combine(temp,"mixed-boundaries.json")) { Language = "ru" });
            using var owner = new Form { Opacity = 0, ShowInTaskbar = false };
            using var map = new MapCanvas(project,l); owner.Controls.Add(map); owner.Show();
            using var handler = new AiracErrorHandler("network");
            using var http = new HttpClient(handler);
            using var client = new AiracClient(http,Path.Combine(temp,"mixed-boundaries-cache"));
            AirDialog(() => Dialogs.ImportAirac(owner,l,map,(_,_) => false,client),dialog =>
            {
                var path = AirInputs(dialog).OfType<ComboBox>().Single(combo => combo.Items.Contains(mixed));
                var contour = AirInputs(dialog).OfType<ComboBox>().Single(combo => combo.Items.Cast<string>().Any(item => item.EndsWith(". UWWW FIR",StringComparison.Ordinal)));
                var error = AirInput<Label>(dialog,"AiracBoundaryError");
                Check(contour.Enabled && contour.SelectedIndex >= 0 && !error.Visible,"the valid boundary is offered on dialog open");
                path.SelectedItem = open;
                Check(contour.Items.Count == 0 && !contour.Enabled && error.Visible && error.Text == l.T(message),"an entirely open file shows the closure error beside the empty list");
                path.SelectedItem = mixed;
                Check(contour.Enabled && contour.Items.Cast<string>().Any(item => item.EndsWith(". UWWW FIR",StringComparison.Ordinal)) && !error.Visible,"selecting a valid file clears the error");
                Check(handler.Calls == 0,"selecting a contour uses local geometry only");
            });
        });
        Run("AIRAC server failures show a generic localized download error and remain retryable",() =>
        {
            foreach (string language in new[] { "en","ru" }) foreach (string failure in new[] { "schema","unavailable","http","json","network","timeout","sqlite","unexpected" })
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"airac-error-" + language + ".json")) { Language = language });
                string boundary = Path.Combine(temp,"airac-error.fir"); File.WriteAllText(boundary,"T;FIR;0;0;\nT;FIR;0;4;\nT;FIR;4;4;\nT;FIR;4;0;\nT;FIR;0;0;\n");
                var project = new SectorProject(); project.Open(boundary);
                string target = Path.Combine(temp,"airac-error-target.vor"); File.WriteAllText(target,"");
                using var owner = new Form { Opacity = 0,ShowInTaskbar = false };
                using var map = new MapCanvas(project,l) { Current=project.Open(target) }; owner.Controls.Add(map); owner.Show();
                using var handler = new AiracErrorHandler(failure); using var http = new HttpClient(handler); using var client = new AiracClient(http,Path.Combine(temp,"airac-error-cache-" + failure + language));
                int stage = 0,ticks = 0,previousCalls = 0; bool imported = false; Exception? error = null;
                IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(child => Children(child).Prepend(child));
                using var timer = new System.Windows.Forms.Timer { Interval = 30 };
                timer.Tick += (_,_) =>
                {
                    var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return;
                    try
                    {
                        if (++ticks > 200) throw new Exception("AIRAC failure workflow timed out: " + failure);
                        var controls = Children(window).ToArray(); var load = controls.OfType<Button>().Single(button => button.Text == l.T("Download / preview")); var commit = controls.OfType<Button>().Single(button => button.Text == l.T("Replace from AIRAC"));
                        if (stage == 0) { stage = 1; load.PerformClick(); return; }
                        if (!window.Content.Enabled || !load.Enabled) return;
                        var info = controls.OfType<TextBox>().Single(box => box.ReadOnly && box.Multiline);
                        Check(info.Text == l.T("Failed to load AIRAC."),"no technical server or database details reach the client: " + failure + ": " + info.Text);
                        Check(commit.Enabled && !window.UseWaitCursor && !imported,"failed load restores controls without importing anything");
                        Check(!controls.OfType<MapCanvas>().Single().Scene().Any(),"failed load clears the preview");
                        if (stage == 1) { previousCalls = handler.Calls; stage = 2; load.PerformClick(); return; }
                        Check(handler.Calls > previousCalls,"retry performs another request"); timer.Stop(); window.Close();
                    }
                    catch (Exception ex) { error = ex; timer.Stop(); window.Close(); }
                };
                timer.Start(); Dialogs.ImportAirac(owner,l,map,(_,_) => { imported = true; return true; },client);
                if (error != null) throw error; Check(stage == 2 && !imported,"failed download stays retryable without committing data");
            }
        });
        Run("AIRAC input validation retains actionable messages before any server request",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"airac-error-validation.json")) { Language = "ru" });
            using var owner = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l); owner.Controls.Add(map); owner.Show();
            using var handler = new AiracErrorHandler("network"); using var http = new HttpClient(handler); using var client = new AiracClient(http,Path.Combine(temp,"airac-error-validation-cache"));
            Exception? error = null; using var timer = new System.Windows.Forms.Timer { Interval = 30 };
            timer.Tick += (_,_) =>
            {
                var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return; timer.Stop();
                try
                {
                    IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(child => Children(child).Prepend(child));
                    var controls = Children(window).ToArray(); controls.OfType<Button>().Single(button => button.Text == l.T("Download / preview")).PerformClick();
                    Check(controls.OfType<TextBox>().Single(box => box.ReadOnly && box.Multiline).Text == l.T("Select a closed FIR boundary first."),"missing FIR message remains useful");
                    Check(handler.Calls == 0,"invalid input never reaches the server");
                }
                catch (Exception ex) { error = ex; }
                window.Close();
            };
            timer.Start(); Dialogs.ImportAirac(owner,l,map,(_,_) => false,client); if (error != null) throw error;
        });
    }
}

internal sealed class AiracErrorHandler(string failure) : HttpMessageHandler
{
    public int Calls { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        Calls++;
        if (failure == "network") return Task.FromException<HttpResponseMessage>(new HttpRequestException("private server diagnostic: backend.internal"));
        if (failure == "timeout") return Task.FromException<HttpResponseMessage>(new TaskCanceledException("private timeout diagnostic"));
        if (failure == "unexpected") return Task.FromException<HttpResponseMessage>(new InvalidOperationException("private backend diagnostic"));
        if (failure is "unavailable" or "http") return Task.FromResult(new HttpResponseMessage(failure == "unavailable" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.InternalServerError) { Content = new StringContent("private server failure") });
        if (failure == "json") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("private non-JSON backend response") });
        byte[] bytes = "not a SQLite database"u8.ToArray();
        if (request.RequestUri!.AbsolutePath == "/api/airac")
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { version = "261001",schemaVersion = failure == "schema" ? 1 : 2,bytes = bytes.Length,sha256 = Convert.ToHexString(SHA256.HashData(bytes)),downloadUrl = "/airac.sqlite" })) });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }
}
