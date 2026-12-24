namespace K7Mix.Core;

/// <summary>Finds the maker's words at the two ends of a title.</summary>
public static class BrandedTitle
{
    public static (string Lead, string Middle, string Tail) Split(string title, IReadOnlyCollection<string> words)
    {
        var all = title.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Maker(string word) => words.Contains(word, StringComparer.OrdinalIgnoreCase);
        var from = 0;
        while (from < all.Length && Maker(all[from])) from++;
        var to = all.Length;
        while (to > from && Maker(all[to - 1])) to--;
        return (string.Join(' ', all[..from]), string.Join(' ', all[from..to]), string.Join(' ', all[to..]));
    }
}
