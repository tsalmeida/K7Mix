using Android.Content;
using Android.Provider;

namespace K7Mix.Droid;

/// <summary>The tapes on the phone: the .k7m files in the app's own folder (Android/data/org.tekhnexos.k7mix/files).</summary>
internal static class Library
{
    public static string Folder { get; } =
        (Android.App.Application.Context.GetExternalFilesDir(null) ?? Android.App.Application.Context.FilesDir)!.AbsolutePath;

    public static string Scratch { get; } = Path.Combine(Android.App.Application.Context.CacheDir!.AbsolutePath, "tape");

    public static List<FileInfo> Tapes() =>
        new DirectoryInfo(Folder).EnumerateFiles("*.k7m")
            .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Copies a tape into the library, replacing one of the same name.</summary>
    public static string Add(ContentResolver resolver, Android.Net.Uri uri)
    {
        var name = NameOf(resolver, uri);
        if (!name.EndsWith(".k7m", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{name} is not a .k7m tape.");
        var target = Path.Combine(Folder, name);
        var part = target + ".part";
        using (var from = resolver.OpenInputStream(uri) ?? throw new IOException($"{name} could not be opened."))
        using (var to = File.Create(part))
            from.CopyTo(to);
        File.Move(part, target, true);
        return target;
    }

    private static string NameOf(ContentResolver resolver, Android.Net.Uri uri)
    {
        if (uri.Scheme == "content")
        {
            using var row = resolver.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
            if (row is not null && row.MoveToFirst() && row.GetString(0) is { Length: > 0 } name)
                return Path.GetFileName(name);
        }
        return Path.GetFileName(uri.LastPathSegment ?? "tape.k7m");
    }
}
