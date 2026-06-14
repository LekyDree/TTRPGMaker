namespace TTRPGMaker.Formulas;

/// <summary>
/// Helper for producing "did you mean 'X'?" suggestions when a formula
/// references an ability or attribute name that doesn't exist.
///
/// Uses Levenshtein distance (the minimum number of single-character
/// edits - insertions, deletions, substitutions - needed to turn one
/// string into another) as a simple measure of "how close is this typo
/// to a real name?".
/// </summary>
public static class NameSuggester
{
    /// <summary>
    /// Returns the candidate closest to <paramref name="target"/>, if any
    /// candidate is "close enough" to be worth suggesting. Returns null
    /// if no candidate is close enough (to avoid suggesting something
    /// wildly unrelated, which would be more confusing than helpful).
    ///
    /// Comparison is case-insensitive, since users may not remember the
    /// exact capitalization of a name they typed correctly otherwise.
    /// </summary>
    public static string? SuggestClosest(string target, IEnumerable<string> candidates)
    {
        string? best = null;
        int bestDistance = int.MaxValue;

        foreach (var candidate in candidates)
        {
            int distance = LevenshteinDistance(target.ToLowerInvariant(), candidate.ToLowerInvariant());

            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }

        if (best is null) return null;

        // Only suggest if the typo is "small" relative to the word length -
        // e.g. allow 1 edit for short names, up to ~30% of the length for
        // longer ones. This avoids suggesting "Strength" for "X".
        int maxAllowedDistance = Math.Max(1, target.Length / 3);

        return bestDistance <= maxAllowedDistance ? best : null;
    }

    /// <summary>
    /// Classic dynamic-programming Levenshtein distance between two strings.
    /// </summary>
    private static int LevenshteinDistance(string a, string b)
    {
        var distances = new int[a.Length + 1, b.Length + 1];

        for (int i = 0; i <= a.Length; i++) distances[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) distances[0, j] = j;

        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;

                distances[i, j] = Math.Min(
                    Math.Min(
                        distances[i - 1, j] + 1,     // deletion
                        distances[i, j - 1] + 1),    // insertion
                    distances[i - 1, j - 1] + cost   // substitution
                );
            }
        }

        return distances[a.Length, b.Length];
    }
}
