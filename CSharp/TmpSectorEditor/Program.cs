using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace TmpSectorEditor;

internal static class Program
{
    internal static string ProductName { get; } = typeof(Program).Assembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [STAThread]
    private static int Main(string[] args)
    {
        bool smoke = args.Length == 2 && args[0] == "--smoke-test";
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        SetCurrentProcessExplicitAppUserModelID("TMP.SectorEditor");
        ApplicationConfiguration.Initialize();
        Theme.EnableNativeDarkMode();
        Application.ThreadException += (_, e) =>
        {
            if (smoke) { File.WriteAllText(args[1] + ".error", e.Exception.ToString()); Environment.ExitCode = 1; Application.Exit(); }
            else MessageBox.Show(e.Exception.Message, ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        using var main = new MainWindow();
        using var timer = new System.Windows.Forms.Timer { Interval = 500 };
        if (smoke)
        {
            main.Opacity = 0; main.ShowInTaskbar = false;
            main.Shown += (_, _) => timer.Start();
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                using var bitmap = new Bitmap(main.Width, main.Height);
                main.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size)); bitmap.Save(args[1]); main.Close();
            };
        }
        else main.Shown += (_, _) =>
        {
            bool restored = main.InitializeRecovery();
            if (!restored && args.FirstOrDefault() is { } path && File.Exists(path)) main.OpenFile(path,Path.GetExtension(path).Equals(".isc",StringComparison.OrdinalIgnoreCase));
        };
        Application.Run(main);
        return Environment.ExitCode;
    }
}
