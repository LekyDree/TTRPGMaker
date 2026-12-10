namespace TTRPGMaker.Api.Abilities;

public static class CopyNaming
{
    /// <summary>
    /// "X (copy)", then "X (copy 2)", "X (copy 3)"... whichever isn't in
    /// <paramref name="takenNames"/>. The base name is shortened (by characters,
    /// not UTF-16 units) so the result fits within <paramref name="maxLength"/>.
    /// </summary>
    public static string UniqueCopyName(string baseName, IReadOnlySet<string> takenNames, int? maxLength)
    {
        for (var n = 1; ; n++)
        {
            var suffix = n == 1 ? " (copy)" : $" (copy {n})";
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
