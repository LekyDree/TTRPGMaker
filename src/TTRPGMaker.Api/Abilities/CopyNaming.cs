namespace TTRPGMaker.Api.Abilities;

public static class CopyNaming
{
    /// <summary>
    /// "X Copy", then "X Copy 2", "X Copy 3"... whichever isn't in
    /// <paramref name="takenNames"/>. The base name is shortened (by characters,
    /// not UTF-16 units) so the result fits within <paramref name="maxLength"/>.
    /// </summary>
    public static string UniqueCopyName(string baseName, IReadOnlySet<string> takenNames, int? maxLength) =>
        UniqueName(baseName, takenNames, maxLength, n => n == 1 ? " Copy" : $" Copy {n}");

    /// <summary>
    /// "X (2)", then "X (3)"... whichever isn't in <paramref name="takenNames"/>.
    /// Used when an ability is added to a character that already has one with the
    /// same name and the request asks to keep both.
    /// </summary>
    public static string UniqueNumberedName(string baseName, IReadOnlySet<string> takenNames, int? maxLength) =>
        UniqueName(baseName, takenNames, maxLength, n => $" ({n + 1})");

    private static string UniqueName(string baseName, IReadOnlySet<string> takenNames, int? maxLength, Func<int, string> suffixFor)
    {
        for (var n = 1; ; n++)
        {
            var suffix = suffixFor(n);
            var name = baseName + suffix;

            if (maxLength is { } max && name.EnumerateRunes().Count() > max)
            {
                var keep = Math.Max(0, max - suffix.Length);
                var runes = baseName.EnumerateRunes().Take(keep).Select(r => r.ToString());
                name = string.Concat(runes) + suffix;
            }

            if (!takenNames.Contains(name))
            {
                return name;
            }
        }
    }
}
