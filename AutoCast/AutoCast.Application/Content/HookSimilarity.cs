using System.Text.RegularExpressions;

namespace AutoCast.Application.Content;

/// <summary>
/// Computes normalized token-set (Jaccard) similarity between two script hooks, exactly as
/// specified in <c>docs/decisions/DISC-02-quality-thresholds.md</c>'s repetition check
/// (TASK-CONTENT-05): lower-cased, punctuation-stripped words compared as sets.
/// </summary>
public static partial class HookSimilarity
{
    /// <summary>
    /// Computes the Jaccard similarity (|A ∩ B| / |A ∪ B|) between the normalized token sets of two
    /// hooks. Two hooks that normalize to no tokens at all are treated as identical (similarity 1)
    /// only when both are empty; otherwise a hook with no tokens is dissimilar (similarity 0) to
    /// one that has tokens.
    /// </summary>
    public static double Jaccard(string first, string second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        var firstTokens = Tokenize(first);
        var secondTokens = Tokenize(second);

        if (firstTokens.Count == 0 && secondTokens.Count == 0)
        {
            return 1.0;
        }

        if (firstTokens.Count == 0 || secondTokens.Count == 0)
        {
            return 0.0;
        }

        var intersectionCount = firstTokens.Count(secondTokens.Contains);
        var unionCount = firstTokens.Count + secondTokens.Count - intersectionCount;
        return unionCount == 0 ? 0.0 : (double)intersectionCount / unionCount;
    }

    private static HashSet<string> Tokenize(string text) =>
        PunctuationPattern()
            .Replace(text.ToLowerInvariant(), " ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"[^\w\s]")]
    private static partial Regex PunctuationPattern();
}
