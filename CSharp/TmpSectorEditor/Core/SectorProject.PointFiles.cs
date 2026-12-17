namespace TmpSectorEditor.Core;

public sealed partial class SectorProject
{
    readonly HashSet<string> catalogFiles = new(StringComparer.OrdinalIgnoreCase);
    bool IsCatalogFile(Document document) => document.Path != null && catalogFiles.Contains(document.Path);

    void LoadSectorPointFiles(IEnumerable<string> declaredDirectories,CancellationToken cancellationToken = default,HashSet<string>? discovered = null,IEnumerable<string>? linkedFiles = null)
    {
        // INFO folders define sector membership. Folder and Include themselves
        // are only search roots unless explicitly declared by this sector.
        var roots = new List<string>();
        bool Within(string path, string root) => path.Equals(root,StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        foreach (string directory in declaredDirectories.OrderBy(p => p.Length).ThenBy(p => p,StringComparer.OrdinalIgnoreCase))
            if (!roots.Any(root => Within(directory,root))) roots.Add(directory);

        // Referenced airport files also make neighbouring point files available,
        // including sectors without INFO subfolders. Shared roots stay excluded.
        var adjacent = (linkedFiles ?? Documents.Keys).Select(Path.GetDirectoryName).OfType<string>()
            .Where(directory => !Directories.Take(2).Contains(directory,StringComparer.OrdinalIgnoreCase) && !roots.Any(root => Within(directory,root)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var scope in roots.Select(root => (Root: root, Recursive: true)).Concat(adjacent.Select(root => (Root: root, Recursive: false))))
        {
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = scope.Recursive, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
                var paths = Directory.EnumerateFiles(scope.Root,"*",options).Where(path => !BackupStore.Contains(path) && Formats.PointFields.ContainsKey(Formats.Ext(path))).Order(StringComparer.OrdinalIgnoreCase);
                foreach (string path in paths)
                {
                    cancellationToken.ThrowIfCancellationRequested(); discovered?.Add(path);
                    if (Documents.ContainsKey(path)) continue;
                    try { var document = Open(path); catalogFiles.Add(document.Path!); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
