namespace K7Mix;

/// <summary>Where a file picker starts.</summary>
internal static class PickerFolder
{
    /// <summary>The folder, or the closest one above it that still exists.</summary>
    public static string? Nearest(string? folder)
    {
        while (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
            folder = Path.GetDirectoryName(folder);
        return string.IsNullOrEmpty(folder) ? null : folder;
    }
}
