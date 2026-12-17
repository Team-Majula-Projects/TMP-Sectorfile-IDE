namespace TmpSectorEditor.Core;

internal static class AppResources
{
    public static Stream Open(string directory, string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, directory, fileName);
        if (File.Exists(path)) return File.OpenRead(path);

        return typeof(AppResources).Assembly.GetManifestResourceStream("TmpSectorEditor." + fileName)
            ?? throw new FileNotFoundException($"Application resource '{fileName}' is missing.", path);
    }

    public static string ReadText(string fileName)
    {
        using var reader = new StreamReader(Open("Resources", fileName));
        return reader.ReadToEnd();
    }
}
