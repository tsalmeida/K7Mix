using Foundation;

namespace K7Mix.Ios;

/// <summary>The tapes on the phone: the .k7m files in the app's Documents folder, which the Files app shows.</summary>
public static class Library
{
    public static string Folder { get; } =
        NSFileManager.DefaultManager.GetUrl(NSSearchPathDirectory.DocumentDirectory, NSSearchPathDomain.User, null, true, out _)!.Path!;

    public static string Scratch { get; } = Path.Combine(Path.GetTempPath(), "tapes");

    public static List<FileInfo> Tapes() =>
        new DirectoryInfo(Folder).EnumerateFiles("*.k7m")
            .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>Copies a tape into the library, replacing one of the same name.</summary>
    public static void Add(NSUrl url)
    {
        var scoped = url.StartAccessingSecurityScopedResource();
        try
        {
            var target = Path.Combine(Folder, Path.GetFileName(url.Path!));
            if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(url.Path!), StringComparison.Ordinal)) return;
            File.Copy(url.Path!, target, overwrite: true);
        }
        finally
        {
            if (scoped) url.StopAccessingSecurityScopedResource();
        }
    }
}
